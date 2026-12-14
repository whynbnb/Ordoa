using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Ordoa.Core.FileSystems;
using Ordoa.Core.Util;
using Ordoa.Core.Localization;

namespace Ordoa.Core.Services;

public sealed record ArchiveProgress(int Processed, int Total, long BytesProcessed, long TotalBytes, string CurrentItem);

public static class ArchiveService
{
    public static bool IsSupportedArchive(string fileName)
        => GetArchiveKind(fileName) != ArchiveKind.None;

    private enum ArchiveKind
    {
        None,
        Zip,
        Tar,
        TarGz,
        TarZstd,
        TarXz,
        SevenZip,
        Rar,
    }

    private static ArchiveKind GetArchiveKind(string fileName)
    {
        var lower = fileName.ToLowerInvariant();
        if (lower.EndsWith(".zip", StringComparison.Ordinal))
            return ArchiveKind.Zip;
        if (lower.EndsWith(".tar.gz", StringComparison.Ordinal) || lower.EndsWith(".tgz", StringComparison.Ordinal))
            return ArchiveKind.TarGz;
        if (lower.EndsWith(".tar.zst", StringComparison.Ordinal) || lower.EndsWith(".tzst", StringComparison.Ordinal))
            return ArchiveKind.TarZstd;
        if (lower.EndsWith(".tar.xz", StringComparison.Ordinal) || lower.EndsWith(".txz", StringComparison.Ordinal))
            return ArchiveKind.TarXz;
        if (lower.EndsWith(".tar", StringComparison.Ordinal))
            return ArchiveKind.Tar;
        if (lower.EndsWith(".7z", StringComparison.Ordinal))
            return ArchiveKind.SevenZip;
        if (lower.EndsWith(".rar", StringComparison.Ordinal))
            return ArchiveKind.Rar;
        return ArchiveKind.None;
    }

    public static string GetArchiveStem(string fileName)
    {
        var lower = fileName.ToLowerInvariant();
        if (lower.EndsWith(".tar.gz", StringComparison.Ordinal))
            return fileName[..^7];
        if (lower.EndsWith(".tar.zst", StringComparison.Ordinal))
            return fileName[..^8];
        if (lower.EndsWith(".tar.xz", StringComparison.Ordinal))
            return fileName[..^7];
        if (lower.EndsWith(".tzst", StringComparison.Ordinal))
            return fileName[..^5];
        if (lower.EndsWith(".txz", StringComparison.Ordinal))
            return fileName[..^4];
        var dot = fileName.LastIndexOf('.');
        return dot > 0 ? fileName[..dot] : fileName;
    }

    public static Task CreateAsync(IReadOnlyList<string> paths, string destinationArchive,
        IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var kind = GetArchiveKind(destinationArchive);
            if (kind is ArchiveKind.None or ArchiveKind.SevenZip or ArchiveKind.Rar)
                throw new NotSupportedException(L10n.T("仅支持 zip、tar、tar.gz、tar.zst 和 tar.xz 格式"));

            var items = Scan(paths, destinationArchive, cancellationToken);
            if (items.Count == 0)
                throw new InvalidOperationException(L10n.T("没有可压缩的文件"));

            var existed = File.Exists(destinationArchive);
            try
            {
                if (kind == ArchiveKind.Zip)
                    CreateZip(items, destinationArchive, progress, cancellationToken);
                else if (kind is ArchiveKind.TarZstd or ArchiveKind.TarXz)
                    CreateCompressedTar(items, destinationArchive, kind, progress, cancellationToken);
                else
                    CreateTar(items, destinationArchive, kind == ArchiveKind.TarGz, progress, cancellationToken);
            }
            catch
            {
                if (!existed)
                {
                    try { File.Delete(destinationArchive); } catch { /* best effort */ }
                }
                throw;
            }
        }, cancellationToken);
    }

    public static Task Create7zAsync(IReadOnlyList<string> paths, string destinationArchive, int level = 5,
        int splitMb = 0, string? password = null, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            if (!SevenZipTool.IsAvailable)
                throw new NotSupportedException(L10n.T("需要安装 7z 命令行工具才能创建 7z 压缩包"));
            var existed = File.Exists(destinationArchive);
            try
            {
                SevenZipTool.Create(destinationArchive, paths, level, splitMb, cancellationToken, password);
            }
            catch
            {
                if (!existed)
                {
                    try { File.Delete(destinationArchive); } catch { /* best effort */ }
                }
                throw;
            }
        }, cancellationToken);
    }

    public static Task<string> ExtractAsync(string archivePath, string destinationParent, bool createSubfolder = true,
        IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default,
        string? password = null)
    {
        return Task.Run(() =>
        {
            var kind = GetArchiveKind(archivePath);
            if (kind == ArchiveKind.None)
                throw new NotSupportedException(L10n.T("仅支持 zip、tar、tar.gz、7z 和 rar 格式"));

            var stem = GetArchiveStem(Path.GetFileName(archivePath));
            var destination = createSubfolder
                ? MakeUniqueDirectory(destinationParent, stem)
                : destinationParent;
            Directory.CreateDirectory(destination);

            if (kind == ArchiveKind.Zip)
                ExtractZip(archivePath, destination, null, progress, cancellationToken, password);
            else if (kind is ArchiveKind.SevenZip or ArchiveKind.Rar)
            {
                Directory.CreateDirectory(destination);
                SevenZipTool.Extract(archivePath, destination, null, cancellationToken, password);
            }
            else if (kind is ArchiveKind.TarZstd or ArchiveKind.TarXz)
                ExtractCompressedTar(archivePath, destination, kind, null, progress, cancellationToken);
            else
                ExtractTar(archivePath, destination, kind == ArchiveKind.TarGz, null, progress, cancellationToken);

            return destination;
        }, cancellationToken);
    }

    /// <summary>Extract selected archive entries (or all when the list is empty) to a folder.</summary>
    public static Task<string> ExtractSelectionAsync(string archivePath, string destinationParent,
        IReadOnlyList<string> entryPaths, bool createSubfolder = false, string? password = null,
        IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var kind = GetArchiveKind(archivePath);
            if (kind == ArchiveKind.None)
                throw new NotSupportedException(L10n.T("仅支持 zip、tar、tar.gz、7z 和 rar 格式"));

            var destination = createSubfolder
                ? MakeUniqueDirectory(destinationParent, GetArchiveStem(Path.GetFileName(archivePath)))
                : destinationParent;
            Directory.CreateDirectory(destination);

            var selected = entryPaths
                .Select(path => path.Replace('\\', '/').TrimStart('/'))
                .Where(path => path.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var selection = selected.Count == 0 ? null : selected;

            if (kind == ArchiveKind.Zip)
                ExtractZip(archivePath, destination, selection, progress, cancellationToken, password);
            else if (kind is ArchiveKind.SevenZip or ArchiveKind.Rar)
                SevenZipTool.Extract(archivePath, destination, selected.Count == 0 ? null : selected,
                    cancellationToken, password);
            else if (kind is ArchiveKind.TarZstd or ArchiveKind.TarXz)
                ExtractCompressedTar(archivePath, destination, kind, selection, progress, cancellationToken);
            else
                ExtractTar(archivePath, destination, kind == ArchiveKind.TarGz, selection, progress,
                    cancellationToken);

            return destination;
        }, cancellationToken);
    }

    private sealed record ArchiveItem(string FullPath, string EntryName, long Size, DateTimeOffset Modified, bool IsDirectory);

    private static List<ArchiveItem> Scan(IReadOnlyList<string> paths, string destinationArchive, CancellationToken cancellationToken)
    {
        var result = new List<ArchiveItem>();
        var destinationFull = Path.GetFullPath(destinationArchive);

        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Directory.Exists(path))
            {
                var baseName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
                var root = new DirectoryInfo(path);
                foreach (var info in root.EnumerateFileSystemInfos("*", new EnumerationOptions
                         {
                             RecurseSubdirectories = true,
                             IgnoreInaccessible = true,
                             AttributesToSkip = FileAttributes.ReparsePoint,
                             ReturnSpecialDirectories = false,
                         }))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (string.Equals(Path.GetFullPath(info.FullName), destinationFull, StringComparison.Ordinal))
                        continue;
                    var isDirectory = info is DirectoryInfo;
                    var isLink = (info.Attributes & FileAttributes.ReparsePoint) != 0;
                    if (isLink)
                        continue;

                    var relative = Path.GetRelativePath(path, info.FullName).Replace('\\', '/');
                    var entryName = $"{baseName}/{relative}";
                    result.Add(new ArchiveItem(info.FullName, entryName, isDirectory ? 0 : ((FileInfo)info).Length,
                        info.LastWriteTimeUtc, isDirectory));
                }

                result.Add(new ArchiveItem(path, baseName + "/", 0, root.LastWriteTimeUtc, true));
            }
            else if (File.Exists(path))
            {
                if (string.Equals(Path.GetFullPath(path), destinationFull, StringComparison.Ordinal))
                    continue;
                var info = new FileInfo(path);
                result.Add(new ArchiveItem(path, info.Name, info.Length, info.LastWriteTimeUtc, false));
            }
        }

        return result;
    }

    private static void CreateZip(List<ArchiveItem> items, string destination,
        IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        using var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            256 * 1024, FileOptions.Asynchronous);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8);
        long doneBytes = 0;
        var totalBytes = items.Sum(i => i.Size);

        for (var index = 0; index < items.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = items[index];
            if (item.IsDirectory)
            {
                archive.CreateEntry(item.EntryName.TrimEnd('/') + "/");
                continue;
            }

            var entry = archive.CreateEntry(item.EntryName, CompressionLevel.Optimal);
            entry.LastWriteTime = ClampZipTime(item.Modified);
            using var source = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                128 * 1024, FileOptions.SequentialScan);
            using var target = entry.Open();
            CopyWithProgress(source, target, chunk =>
            {
                doneBytes += chunk;
                progress?.Report(new ArchiveProgress(index + 1, items.Count, doneBytes, totalBytes, item.EntryName));
            }, cancellationToken);
        }
    }

    private static DateTimeOffset ClampZipTime(DateTimeOffset value)
    {
        var local = value.ToLocalTime();
        if (local.Year < 1980)
            return new DateTimeOffset(new DateTime(1980, 1, 2, 0, 0, 0, DateTimeKind.Local));
        if (local.Year > 2107)
            return new DateTimeOffset(new DateTime(2107, 12, 30, 0, 0, 0, DateTimeKind.Local));
        return value;
    }

    private static void CreateTar(List<ArchiveItem> items, string destination, bool gzip,
        IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        using var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            256 * 1024, FileOptions.Asynchronous);
        Stream sink = gzip ? new GZipStream(file, CompressionLevel.SmallestSize, leaveOpen: true) : file;
        try
        {
            using var writer = new TarWriter(sink, TarEntryFormat.Pax, leaveOpen: true);
            long doneBytes = 0;
            var totalBytes = items.Sum(i => i.Size);

            for (var index = 0; index < items.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var item = items[index];
                if (item.IsDirectory)
                {
                    var directoryEntry = new PaxTarEntry(TarEntryType.Directory, item.EntryName.TrimEnd('/') + "/")
                    {
                        ModificationTime = item.Modified,
                    };
                    writer.WriteEntry(directoryEntry);
                    continue;
                }

                using var source = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                    128 * 1024, FileOptions.SequentialScan);
                var entry = new PaxTarEntry(TarEntryType.RegularFile, item.EntryName)
                {
                    ModificationTime = item.Modified,
                    DataStream = source,
                };
                writer.WriteEntry(entry);
                doneBytes += item.Size;
                progress?.Report(new ArchiveProgress(index + 1, items.Count, doneBytes, totalBytes, item.EntryName));
            }
        }
        finally
        {
            if (gzip)
                sink.Dispose();
        }
    }

    private static void CreateCompressedTar(List<ArchiveItem> items, string destination, ArchiveKind kind,
        IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        var temp = Path.Combine(Path.GetTempPath(), "ordoa-tar-" + Guid.NewGuid().ToString("N") + ".tar");
        try
        {
            CreateTar(items, temp, gzip: false, progress, cancellationToken);
            var toolKind = kind == ArchiveKind.TarZstd ? CompressedTarTool.Kind.Zstd : CompressedTarTool.Kind.Xz;
            if (!CompressedTarTool.IsAvailable(toolKind))
                throw new NotSupportedException(kind == ArchiveKind.TarZstd
                    ? L10n.T("需要安装 zstd 命令行工具才能创建 tar.zst")
                    : L10n.T("需要安装 xz 命令行工具才能创建 tar.xz"));
            CompressedTarTool.CompressAsync(toolKind, temp, destination, cancellationToken)
                .GetAwaiter().GetResult();
        }
        finally
        {
            try { File.Delete(temp); } catch { /* ignore */ }
        }
    }

    private static void ExtractCompressedTar(string archivePath, string destination, ArchiveKind kind,
        IReadOnlyList<string>? selection, IProgress<ArchiveProgress>? progress,
        CancellationToken cancellationToken)
    {
        var temp = Path.Combine(Path.GetTempPath(), "ordoa-tar-" + Guid.NewGuid().ToString("N") + ".tar");
        try
        {
            var toolKind = kind == ArchiveKind.TarZstd ? CompressedTarTool.Kind.Zstd : CompressedTarTool.Kind.Xz;
            if (!CompressedTarTool.IsAvailable(toolKind))
                throw new NotSupportedException(kind == ArchiveKind.TarZstd
                    ? L10n.T("需要安装 zstd 命令行工具才能读取 tar.zst")
                    : L10n.T("需要安装 xz 命令行工具才能读取 tar.xz"));
            CompressedTarTool.DecompressAsync(toolKind, archivePath, temp, cancellationToken)
                .GetAwaiter().GetResult();
            ExtractTar(temp, destination, gzip: false, selection, progress, cancellationToken);
        }
        finally
        {
            try { File.Delete(temp); } catch { /* ignore */ }
        }
    }

    private static void ExtractZip(string archivePath, string destination,
        IReadOnlyList<string>? selection, IProgress<ArchiveProgress>? progress,
        CancellationToken cancellationToken, string? password = null)
    {
        if (ZipEncodingHelper.IsEncrypted(archivePath))
        {
            if (!SevenZipTool.IsAvailable)
                throw new NotSupportedException(L10n.T("需要安装 7z 命令行工具才能解压加密的 ZIP 压缩包"));
            if (string.IsNullOrEmpty(password))
                throw new ArchivePasswordRequiredException(Path.GetFullPath(archivePath));
            SevenZipTool.Extract(archivePath, destination, selection, cancellationToken, password);
            return;
        }

        using var archive = ZipEncodingHelper.OpenRead(archivePath);
        var destinationFull = Path.GetFullPath(destination);
        var total = archive.Entries.Count;
        long totalBytes = 0;
        foreach (var entry in archive.Entries)
        {
            if (!IsSelected(entry.FullName, selection) ||
                entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                continue;
            totalBytes += entry.Length;
        }
        var processed = 0;
        long doneBytes = 0;

        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            processed++;
            if (!IsSelected(entry.FullName, selection))
                continue;
            var target = SafeCombine(destinationFull, entry.FullName);
            if (target is null)
            {
                Log.Warn($"跳过不安全的压缩包条目: {entry.FullName}");
                continue;
            }

            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var source = entry.Open();
            using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
            var entryName = entry.FullName;
            CopyWithProgress(source, output, chunk =>
            {
                doneBytes += chunk;
                progress?.Report(new ArchiveProgress(processed, total, doneBytes, totalBytes, entryName));
            }, cancellationToken);
            try { File.SetLastWriteTimeUtc(target, entry.LastWriteTime.UtcDateTime); } catch { /* ignore */ }
            progress?.Report(new ArchiveProgress(processed, total, doneBytes, totalBytes, entryName));
        }
    }

    private static void ExtractTar(string archivePath, string destination, bool gzip,
        IReadOnlyList<string>? selection, IProgress<ArchiveProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var file = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        Stream sourceStream = gzip ? new GZipStream(file, CompressionMode.Decompress, leaveOpen: true) : file;
        try
        {
            var (totalEntries, totalBytes) = progress is null
                ? (0, 0L)
                : MeasureTar(archivePath, gzip, selection, cancellationToken);
            using var reader = new TarReader(sourceStream, leaveOpen: true);
            var destinationFull = Path.GetFullPath(destination);
            var processed = 0;
            long doneBytes = 0;

            TarEntry? entry;
            while ((entry = reader.GetNextEntry()) is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                processed++;
                if (!IsSelected(entry.Name, selection))
                    continue;
                var target = SafeCombine(destinationFull, entry.Name);
                if (target is null)
                {
                    Log.Warn($"跳过不安全的压缩包条目: {entry.Name}");
                    continue;
                }

                if (entry.EntryType is TarEntryType.Directory)
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                if (entry.EntryType is TarEntryType.SymbolicLink or TarEntryType.HardLink)
                {
                    Log.Warn($"跳过压缩包中的链接: {entry.Name}");
                    continue;
                }

                if (entry.DataStream is null)
                    continue;

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
                var entryName = entry.Name;
                CopyWithProgress(entry.DataStream, output, chunk =>
                {
                    doneBytes += chunk;
                    progress?.Report(new ArchiveProgress(processed, totalEntries, doneBytes, totalBytes, entryName));
                }, cancellationToken);
                try { File.SetLastWriteTimeUtc(target, entry.ModificationTime.UtcDateTime); } catch { /* ignore */ }
                progress?.Report(new ArchiveProgress(processed, totalEntries, doneBytes, totalBytes, entryName));
            }
        }
        finally
        {
            if (gzip)
                sourceStream.Dispose();
        }
    }

    private static (int TotalEntries, long TotalBytes) MeasureTar(string archivePath, bool gzip,
        IReadOnlyList<string>? selection, CancellationToken cancellationToken)
    {
        try
        {
            using var file = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            Stream source = gzip ? new GZipStream(file, CompressionMode.Decompress, leaveOpen: true) : file;
            try
            {
                using var reader = new TarReader(source, leaveOpen: true);
                var entries = 0;
                long bytes = 0;
                TarEntry? entry;
                while ((entry = reader.GetNextEntry()) is not null)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    entries++;
                    if (!IsSelected(entry.Name, selection) ||
                        entry.EntryType is TarEntryType.Directory or TarEntryType.SymbolicLink or
                            TarEntryType.HardLink ||
                        entry.DataStream is null)
                        continue;
                    bytes += entry.Length;
                }
                return (entries, bytes);
            }
            finally
            {
                if (gzip)
                    source.Dispose();
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return (0, 0);
        }
    }

    private static bool IsSelected(string entryName, IReadOnlyList<string>? selection)
    {
        if (selection is null || selection.Count == 0)
            return true;

        var name = entryName.Replace('\\', '/').TrimStart('/');
        foreach (var selected in selection)
        {
            var trimmed = selected.TrimStart('/');
            var directory = trimmed.EndsWith("/*", StringComparison.Ordinal) ? trimmed[..^2] : null;
            if (string.Equals(name, trimmed, StringComparison.Ordinal))
                return true;
            if (directory is not null &&
                name.StartsWith(directory + "/", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static string? SafeCombine(string destinationRoot, string entryName)
    {
        try
        {
            var normalized = entryName.Replace('\\', '/').TrimStart('/');
            if (normalized.Length == 0)
                return null;
            if (OperatingSystem.IsWindows() && normalized.Split('/').Any(segment => segment.Contains(':')))
                return null;

            var root = Path.GetFullPath(destinationRoot).TrimEnd(Path.DirectorySeparatorChar);
            var full = Path.GetFullPath(Path.Combine(root,
                normalized.Replace('/', Path.DirectorySeparatorChar)));
            var prefix = root + Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, StringComparison.Ordinal) &&
                !string.Equals(full, root, StringComparison.Ordinal))
                return null;

            // Refuse to write through a symlink/reparse point that already exists
            // inside the extraction folder.
            var relative = Path.GetRelativePath(root, full);
            var current = root;
            foreach (var segment in relative.Split(Path.DirectorySeparatorChar,
                         StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, segment);
                try
                {
                    if (Path.Exists(current))
                    {
                        var attributes = File.GetAttributes(current);
                        if ((attributes & FileAttributes.ReparsePoint) != 0)
                            return null;
                    }
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    // Component does not exist yet.
                }
            }

            return full;
        }
        catch
        {
            return null;
        }
    }

    private static string MakeUniqueDirectory(string parent, string name)
    {
        Directory.CreateDirectory(parent);
        var candidate = Path.Combine(parent, name);
        if (!Directory.Exists(candidate))
            return candidate;

        for (var i = 2; i < 1000; i++)
        {
            candidate = Path.Combine(parent, $"{name} ({i})");
            if (!Directory.Exists(candidate))
                return candidate;
        }
        return Path.Combine(parent, name + " " + Guid.NewGuid().ToString("N")[..6]);
    }

    private static void CopyWithProgress(Stream source, Stream destination, Action<int> onChunk,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[128 * 1024];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            destination.Write(buffer, 0, read);
            onChunk(read);
        }
    }
}
