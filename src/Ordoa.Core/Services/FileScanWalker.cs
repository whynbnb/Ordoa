namespace Ordoa.Core.Services;

public sealed record FileScanEntry(string Path, long Size);

/// <summary>
/// Safe, reparse-point-free file enumeration shared by the analysis tools.
/// Inaccessible directories are skipped instead of aborting the whole scan.
/// </summary>
public static class FileScanWalker
{
    public static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    public static string[] GetFiles(string directory)
    {
        try
        {
            return Directory.GetFiles(directory, "*", Options);
        }
        catch
        {
            return [];
        }
    }

    public static string[] GetDirectories(string directory)
    {
        try
        {
            return Directory.GetDirectories(directory, "*", Options);
        }
        catch
        {
            return [];
        }
    }

    public static IEnumerable<FileScanEntry> EnumerateFiles(string root, CancellationToken cancellationToken)
    {
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();

            using (var files = OpenEnumerator(directory, directories: false))
            {
                if (files is not null)
                {
                    while (TryMoveNext(files, out var file))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        long size;
                        try
                        {
                            size = new FileInfo(file).Length;
                        }
                        catch
                        {
                            continue;
                        }

                        yield return new FileScanEntry(file, size);
                    }
                }
            }

            using var children = OpenEnumerator(directory, directories: true);
            if (children is not null)
            {
                while (TryMoveNext(children, out var child))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    pending.Push(child);
                }
            }
        }
    }

    private static IEnumerator<string>? OpenEnumerator(string directory, bool directories)
    {
        try
        {
            var sequence = directories
                ? Directory.EnumerateDirectories(directory, "*", Options)
                : Directory.EnumerateFiles(directory, "*", Options);
            return sequence.GetEnumerator();
        }
        catch
        {
            return null;
        }
    }

    private static bool TryMoveNext(IEnumerator<string> enumerator, out string value)
    {
        try
        {
            if (enumerator.MoveNext())
            {
                value = enumerator.Current;
                return true;
            }
        }
        catch
        {
            // Treat a directory that disappears or becomes inaccessible as empty.
        }

        value = string.Empty;
        return false;
    }
}
