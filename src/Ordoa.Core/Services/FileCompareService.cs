using System.Security.Cryptography;
using System.Text;
using Ordoa.Core.Abstractions;
using Ordoa.Core.Localization;
using Ordoa.Core.Models;
using Ordoa.Core.Util;

namespace Ordoa.Core.Services;

public enum FileCompareKind
{
    Identical,
    Text,
    Binary,
}

public enum CompareLineKind
{
    Same,
    Added,
    Removed,
    Changed,
}

public sealed record CompareLine(int? LeftNumber, int? RightNumber, string LeftText, string RightText,
    CompareLineKind Kind);

public sealed record FileCompareResult(
    FileCompareKind Kind,
    FileEntry Left,
    FileEntry Right,
    bool Identical,
    IReadOnlyList<CompareLine> Lines,
    int Added,
    int Removed,
    long? FirstDifferenceOffset,
    string? LeftHash,
    string? RightHash,
    string Summary);

public static class FileCompareService
{
    private const long MaxTextBytes = 8L * 1024 * 1024;
    private const int MaxDiffCells = 4_000_000;

    public static async Task<FileCompareResult> CompareAsync(IFileSystem fileSystem, FileEntry left, FileEntry right,
        CancellationToken cancellationToken = default)
    {
        if (left.IsDirectory || right.IsDirectory)
            throw new NotSupportedException(L10n.T("只能比较文件"));

        if (left.Size > MaxTextBytes || right.Size > MaxTextBytes)
            return await CompareBinaryAsync(fileSystem, left, right, cancellationToken).ConfigureAwait(false);

        var leftBytes = await ReadAllAsync(fileSystem, left, MaxTextBytes, cancellationToken).ConfigureAwait(false);
        var rightBytes = await ReadAllAsync(fileSystem, right, MaxTextBytes, cancellationToken).ConfigureAwait(false);
        if (leftBytes.Length > MaxTextBytes || rightBytes.Length > MaxTextBytes)
            return await CompareBinaryAsync(fileSystem, left, right, cancellationToken).ConfigureAwait(false);

        var leftText = TryDecodeText(leftBytes, left);
        var rightText = TryDecodeText(rightBytes, right);
        if (leftText is not null && rightText is not null)
        {
            var lines = DiffLines(leftText, rightText, out var added, out var removed);
            var identical = added == 0 && removed == 0;
            return new FileCompareResult(
                identical ? FileCompareKind.Identical : FileCompareKind.Text,
                left, right, identical, lines, added, removed, null, null, null,
                identical
                    ? L10n.T("两个文本文件内容相同")
                    : L10n.Format("文本差异：+{0} 行，-{1} 行", added, removed));
        }

        return await CompareBinaryAsync(fileSystem, left, right, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<FileCompareResult> CompareBinaryAsync(IFileSystem fileSystem, FileEntry left,
        FileEntry right, CancellationToken cancellationToken)
    {
        var hashes = await Task.WhenAll(
            HashAsync(fileSystem, left, cancellationToken),
            HashAsync(fileSystem, right, cancellationToken)).ConfigureAwait(false);
        var identical = string.Equals(hashes[0], hashes[1], StringComparison.OrdinalIgnoreCase) &&
                        left.Size == right.Size;

        long? firstDifference = null;
        if (!identical)
            firstDifference = await FindFirstDifferenceAsync(fileSystem, left, right, cancellationToken)
                .ConfigureAwait(false);

        var summary = identical
            ? L10n.T("两个文件内容相同")
            : firstDifference is { } offset
                ? L10n.Format("二进制文件不同，首个差异位于偏移 {0}", offset)
                : L10n.T("二进制文件不同");

        return new FileCompareResult(identical ? FileCompareKind.Identical : FileCompareKind.Binary,
            left, right, identical, [], 0, 0, firstDifference, hashes[0], hashes[1], summary);
    }

    private static async Task<byte[]> ReadAllAsync(IFileSystem fileSystem, FileEntry entry, long limit,
        CancellationToken cancellationToken)
    {
        await using var stream = await fileSystem.OpenReadAsync(entry.Path, cancellationToken).ConfigureAwait(false);
        if (stream.CanSeek)
        {
            var available = Math.Max(0, stream.Length - stream.Position);
            var count = (int)Math.Min(limit + 1, available);
            if (count <= 0)
                return [];
            var exact = new byte[count];
            var total = 0;
            while (total < count)
            {
                var read = await stream.ReadAsync(exact.AsMemory(total, count - total), cancellationToken)
                    .ConfigureAwait(false);
                if (read <= 0)
                    break;
                total += read;
            }
            return total == count ? exact : exact[..total];
        }

        using var memory = new MemoryStream();
        var buffer = new byte[128 * 1024];
        while (memory.Length <= limit)
        {
            var remaining = limit + 1 - memory.Length;
            if (remaining <= 0)
                break;
            var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)),
                cancellationToken).ConfigureAwait(false);
            if (read <= 0)
                break;
            memory.Write(buffer, 0, read);
        }
        return memory.ToArray();
    }

    private static string? TryDecodeText(byte[] bytes, FileEntry entry)
    {
        if (bytes.Length == 0)
            return string.Empty;

        if (Array.IndexOf(bytes, (byte)0) >= 0)
            return null;

        if (!MimeTypes.IsText(entry.Extension) && !LooksLikeText(bytes))
            return null;

        try
        {
            using var reader = new StreamReader(new MemoryStream(bytes),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
                detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: false);
            return reader.ReadToEnd();
        }
        catch
        {
            return null;
        }
    }

    private static bool LooksLikeText(byte[] bytes)
    {
        var sample = Math.Min(bytes.Length, 4096);
        var control = 0;
        for (var i = 0; i < sample; i++)
        {
            var value = bytes[i];
            if (value == 0)
                return false;
            if (value < 0x20 && value is not (9 or 10 or 13))
                control++;
        }
        return control <= Math.Max(1, sample / 100);
    }

    private static List<CompareLine> DiffLines(string left, string right, out int added, out int removed)
    {
        var leftLines = SplitLines(left);
        var rightLines = SplitLines(right);
        var result = new List<CompareLine>();
        added = 0;
        removed = 0;

        if ((long)leftLines.Length * rightLines.Length > MaxDiffCells)
            return DiffLinesLarge(leftLines, rightLines, out added, out removed);

        var n = leftLines.Length;
        var m = rightLines.Length;
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
        {
            for (var j = m - 1; j >= 0; j--)
                lcs[i, j] = leftLines[i] == rightLines[j]
                    ? lcs[i + 1, j + 1] + 1
                    : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        }

        var x = 0;
        var y = 0;
        while (x < n && y < m)
        {
            if (leftLines[x] == rightLines[y])
            {
                result.Add(new CompareLine(x + 1, y + 1, leftLines[x], rightLines[y], CompareLineKind.Same));
                x++;
                y++;
            }
            else if (lcs[x + 1, y] >= lcs[x, y + 1])
            {
                result.Add(new CompareLine(x + 1, null, leftLines[x], string.Empty, CompareLineKind.Removed));
                removed++;
                x++;
            }
            else
            {
                result.Add(new CompareLine(null, y + 1, string.Empty, rightLines[y], CompareLineKind.Added));
                added++;
                y++;
            }
        }

        while (x < n)
        {
            result.Add(new CompareLine(x + 1, null, leftLines[x], string.Empty, CompareLineKind.Removed));
            removed++;
            x++;
        }
        while (y < m)
        {
            result.Add(new CompareLine(null, y + 1, string.Empty, rightLines[y], CompareLineKind.Added));
            added++;
            y++;
        }

        return result;
    }

    private static List<CompareLine> DiffLinesLarge(string[] leftLines, string[] rightLines,
        out int added, out int removed)
    {
        added = 0;
        removed = 0;
        var result = new List<CompareLine>();
        AppendLargeDiff(leftLines, rightLines, 0, 0, result, ref added, ref removed, depth: 0);
        return result;
    }

    private static void AppendLargeDiff(ReadOnlySpan<string> left, ReadOnlySpan<string> right,
        int leftBase, int rightBase, List<CompareLine> result, ref int added, ref int removed, int depth)
    {
        var prefix = 0;
        while (prefix < left.Length && prefix < right.Length && left[prefix] == right[prefix])
            prefix++;
        for (var i = 0; i < prefix; i++)
        {
            result.Add(new CompareLine(leftBase + i + 1, rightBase + i + 1,
                left[i], right[i], CompareLineKind.Same));
        }

        var suffix = 0;
        var maxSuffix = Math.Min(left.Length - prefix, right.Length - prefix);
        while (suffix < maxSuffix &&
               left[left.Length - 1 - suffix] == right[right.Length - 1 - suffix])
            suffix++;

        var n = left.Length - prefix - suffix;
        var m = right.Length - prefix - suffix;
        var leftMid = left.Slice(prefix, n);
        var rightMid = right.Slice(prefix, m);
        var leftStart = leftBase + prefix;
        var rightStart = rightBase + prefix;

        if (n == 0)
        {
            for (var j = 0; j < m; j++)
            {
                result.Add(new CompareLine(null, rightStart + j + 1, string.Empty,
                    rightMid[j], CompareLineKind.Added));
                added++;
            }
        }
        else if (m == 0)
        {
            for (var i = 0; i < n; i++)
            {
                result.Add(new CompareLine(leftStart + i + 1, null, leftMid[i],
                    string.Empty, CompareLineKind.Removed));
                removed++;
            }
        }
        else
        {
            var operations = MyersDiff(leftMid, rightMid);
            if (operations is not null)
            {
                foreach (var operation in operations)
                {
                    switch (operation.Kind)
                    {
                        case DiffOperationKind.Same:
                            result.Add(new CompareLine(leftStart + operation.LeftIndex + 1,
                                rightStart + operation.RightIndex + 1,
                                leftMid[operation.LeftIndex], rightMid[operation.RightIndex],
                                CompareLineKind.Same));
                            break;
                        case DiffOperationKind.Removed:
                            result.Add(new CompareLine(leftStart + operation.LeftIndex + 1, null,
                                leftMid[operation.LeftIndex], string.Empty, CompareLineKind.Removed));
                            removed++;
                            break;
                        case DiffOperationKind.Added:
                            result.Add(new CompareLine(null, rightStart + operation.RightIndex + 1,
                                string.Empty, rightMid[operation.RightIndex], CompareLineKind.Added));
                            added++;
                            break;
                    }
                }
            }
            else if (depth < 32 && TryFindAnchors(leftMid, rightMid, out var anchors))
            {
                var leftPosition = 0;
                var rightPosition = 0;
                foreach (var (anchorLeft, anchorRight) in anchors)
                {
                    AppendLargeDiff(leftMid.Slice(leftPosition, anchorLeft - leftPosition),
                        rightMid.Slice(rightPosition, anchorRight - rightPosition),
                        leftStart + leftPosition, rightStart + rightPosition,
                        result, ref added, ref removed, depth + 1);
                    result.Add(new CompareLine(leftStart + anchorLeft + 1,
                        rightStart + anchorRight + 1, leftMid[anchorLeft], rightMid[anchorRight],
                        CompareLineKind.Same));
                    leftPosition = anchorLeft + 1;
                    rightPosition = anchorRight + 1;
                }
                AppendLargeDiff(leftMid[leftPosition..], rightMid[rightPosition..],
                    leftStart + leftPosition, rightStart + rightPosition,
                    result, ref added, ref removed, depth + 1);
            }
            else
            {
                AppendPositionalDiff(leftMid, rightMid, leftStart, rightStart,
                    result, ref added, ref removed);
            }
        }

        for (var i = 0; i < suffix; i++)
        {
            var leftIndex = leftBase + left.Length - suffix + i;
            var rightIndex = rightBase + right.Length - suffix + i;
            result.Add(new CompareLine(leftIndex + 1, rightIndex + 1,
                left[left.Length - suffix + i], right[right.Length - suffix + i],
                CompareLineKind.Same));
        }
    }

    private static void AppendPositionalDiff(ReadOnlySpan<string> left, ReadOnlySpan<string> right,
        int leftBase, int rightBase, List<CompareLine> result, ref int added, ref int removed)
    {
        var count = Math.Max(left.Length, right.Length);
        for (var i = 0; i < count; i++)
        {
            var hasLeft = i < left.Length;
            var hasRight = i < right.Length;
            if (hasLeft && hasRight && left[i] == right[i])
            {
                result.Add(new CompareLine(leftBase + i + 1, rightBase + i + 1,
                    left[i], right[i], CompareLineKind.Same));
            }
            else if (hasLeft && hasRight)
            {
                result.Add(new CompareLine(leftBase + i + 1, rightBase + i + 1,
                    left[i], right[i], CompareLineKind.Changed));
                added++;
                removed++;
            }
            else if (hasLeft)
            {
                result.Add(new CompareLine(leftBase + i + 1, null, left[i], string.Empty,
                    CompareLineKind.Removed));
                removed++;
            }
            else
            {
                result.Add(new CompareLine(null, rightBase + i + 1, string.Empty, right[i],
                    CompareLineKind.Added));
                added++;
            }
        }
    }

    private static bool TryFindAnchors(ReadOnlySpan<string> left, ReadOnlySpan<string> right,
        out List<(int Left, int Right)> anchors)
    {
        anchors = [];
        if (left.Length == 0 || right.Length == 0)
            return false;

        var leftCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in left)
            leftCounts[line] = leftCounts.TryGetValue(line, out var count) ? Math.Min(2, count + 1) : 1;
        var rightCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in right)
            rightCounts[line] = rightCounts.TryGetValue(line, out var count) ? Math.Min(2, count + 1) : 1;

        var uniqueLeftPositions = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < left.Length; i++)
        {
            if (leftCounts[left[i]] == 1)
                uniqueLeftPositions[left[i]] = i;
        }

        var candidates = new List<(int Left, int Right)>();
        for (var j = 0; j < right.Length; j++)
        {
            var line = right[j];
            if (rightCounts[line] == 1 && uniqueLeftPositions.TryGetValue(line, out var leftIndex))
                candidates.Add((leftIndex, j));
        }
        if (candidates.Count == 0)
            return false;

        candidates.Sort((first, second) => first.Left.CompareTo(second.Left));
        var tails = new List<int>();
        var previous = new int[candidates.Count];
        Array.Fill(previous, -1);
        for (var i = 0; i < candidates.Count; i++)
        {
            var low = 0;
            var high = tails.Count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (candidates[tails[middle]].Right < candidates[i].Right)
                    low = middle + 1;
                else
                    high = middle;
            }
            if (low > 0)
                previous[i] = tails[low - 1];
            if (low == tails.Count)
                tails.Add(i);
            else
                tails[low] = i;
        }

        var chain = new List<(int Left, int Right)>(tails.Count);
        for (var index = tails[^1]; index >= 0; index = previous[index])
            chain.Add(candidates[index]);
        chain.Reverse();
        anchors = chain;
        return anchors.Count > 0;
    }

    private enum DiffOperationKind { Same, Added, Removed }
    private readonly record struct DiffOperation(DiffOperationKind Kind, int LeftIndex, int RightIndex);

    private static List<DiffOperation>? MyersDiff(ReadOnlySpan<string> left, ReadOnlySpan<string> right)
    {
        var n = left.Length;
        var m = right.Length;
        if (n == 0)
            return Enumerable.Range(0, m).Select(i => new DiffOperation(DiffOperationKind.Added, -1, i)).ToList();
        if (m == 0)
            return Enumerable.Range(0, n).Select(i => new DiffOperation(DiffOperationKind.Removed, i, -1)).ToList();

        var max = n + m;
        var cap = Math.Min(max, 2048);
        var trace = new List<int[]>(cap + 1);
        int[] previous = [];
        var found = -1;
        for (var d = 0; d <= cap; d++)
        {
            var v = new int[2 * d + 1];
            var done = false;
            for (var k = -d; k <= d; k += 2)
            {
                int x;
                if (d == 0)
                {
                    x = 0;
                }
                else if (k == -d)
                {
                    x = previous[(k + 1) + (d - 1)];
                }
                else if (k == d)
                {
                    x = previous[(k - 1) + (d - 1)] + 1;
                }
                else
                {
                    var down = previous[(k + 1) + (d - 1)];
                    var rightStep = previous[(k - 1) + (d - 1)] + 1;
                    x = down < rightStep ? rightStep : down;
                }

                var y = x - k;
                while (x < n && y < m && left[x] == right[y])
                {
                    x++;
                    y++;
                }

                v[k + d] = x;
                if (x >= n && y >= m)
                {
                    done = true;
                    break;
                }
            }

            trace.Add(v);
            previous = v;
            if (done)
            {
                found = d;
                break;
            }
        }

        if (found < 0)
            return null;

        var reverse = new List<DiffOperation>();
        var cx = n;
        var cy = m;
        for (var d = found; d > 0; d--)
        {
            var previousV = trace[d - 1];
            var k = cx - cy;
            int previousK;
            if (k == -d || (k != d &&
                            previousV[(k - 1) + (d - 1)] < previousV[(k + 1) + (d - 1)]))
                previousK = k + 1;
            else
                previousK = k - 1;
            var previousX = previousV[previousK + (d - 1)];
            var previousY = previousX - previousK;

            int midX;
            int midY;
            if (previousK == k - 1)
            {
                midX = previousX + 1;
                midY = previousY;
            }
            else
            {
                midX = previousX;
                midY = previousY + 1;
            }

            if (previousK == k - 1)
                reverse.Add(new DiffOperation(DiffOperationKind.Removed, previousX, -1));
            else
                reverse.Add(new DiffOperation(DiffOperationKind.Added, -1, previousY));

            for (var i = (cx - midX) - 1; i >= 0; i--)
                reverse.Add(new DiffOperation(DiffOperationKind.Same, midX + i, midY + i));

            cx = previousX;
            cy = previousY;
        }

        for (var i = cx - 1; i >= 0; i--)
            reverse.Add(new DiffOperation(DiffOperationKind.Same, i, i));

        reverse.Reverse();
        return reverse;
    }

    private static string[] SplitLines(string text)
        => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    private static async Task<int> FillAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            total += read;
        }
        return total;
    }

    private static async Task<string> HashAsync(IFileSystem fileSystem, FileEntry entry,
        CancellationToken cancellationToken)
    {
        await using var stream = await fileSystem.OpenReadAsync(entry.Path, cancellationToken).ConfigureAwait(false);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    private static async Task<long?> FindFirstDifferenceAsync(IFileSystem fileSystem, FileEntry left,
        FileEntry right, CancellationToken cancellationToken)
    {
        await using var leftStream = await fileSystem.OpenReadAsync(left.Path, cancellationToken).ConfigureAwait(false);
        await using var rightStream = await fileSystem.OpenReadAsync(right.Path, cancellationToken).ConfigureAwait(false);
        var leftBuffer = new byte[64 * 1024];
        var rightBuffer = new byte[64 * 1024];
        long offset = 0;
        while (true)
        {
            var leftRead = await FillAsync(leftStream, leftBuffer, cancellationToken).ConfigureAwait(false);
            var rightRead = await FillAsync(rightStream, rightBuffer, cancellationToken).ConfigureAwait(false);
            if (leftRead == 0 && rightRead == 0)
                return null;
            var common = Math.Min(leftRead, rightRead);
            for (var i = 0; i < common; i++)
            {
                if (leftBuffer[i] != rightBuffer[i])
                    return offset + i;
            }
            if (leftRead != rightRead)
                return offset + common;
            offset += leftRead;
        }
    }
}
