using System.Buffers.Binary;
using System.Text;

namespace Ordoa.Core.Util;

/// <summary>
/// Parses the per-item <c>$I</c> metadata record used by the Windows Recycle
/// Bin (Vista format version 1 and Windows 10+ version 2).
/// </summary>
public static class WindowsRecycleInfo
{
    public static bool TryParse(string infoPath, out string originalPath, out long originalSize,
        out DateTimeOffset deletedAt)
    {
        originalPath = string.Empty;
        originalSize = 0;
        deletedAt = DateTimeOffset.Now;
        try
        {
            using var stream = new FileStream(infoPath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            Span<byte> header = stackalloc byte[24];
            stream.ReadExactly(header);

            var version = BinaryPrimitives.ReadInt64LittleEndian(header[..8]);
            originalSize = BinaryPrimitives.ReadInt64LittleEndian(header[8..16]);
            var fileTime = BinaryPrimitives.ReadInt64LittleEndian(header[16..24]);
            if (fileTime > 0 && fileTime <= DateTime.MaxValue.ToFileTimeUtc())
                deletedAt = new DateTimeOffset(DateTime.FromFileTimeUtc(fileTime));

            if (version == 2)
            {
                Span<byte> lengthBytes = stackalloc byte[4];
                stream.ReadExactly(lengthBytes);
                var characters = BinaryPrimitives.ReadInt32LittleEndian(lengthBytes);
                if (characters is > 0 and <= 32768)
                {
                    var pathBytes = new byte[characters * 2];
                    stream.ReadExactly(pathBytes);
                    originalPath = Encoding.Unicode.GetString(pathBytes).TrimEnd('\0');
                }
                else
                {
                    // A few builds omit the length and store a plain
                    // null-terminated string after the header.
                    originalPath = ReadRemainingString(stream);
                }
            }
            else
            {
                originalPath = ReadRemainingString(stream);
            }

            originalPath = originalPath.TrimEnd('\0');
            return originalPath.Length > 0 && IsWindowsRooted(originalPath);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Windows drive or UNC path. This is deliberately independent of the
    /// host OS so the parser stays testable on Linux and macOS.
    /// </summary>
    private static bool IsWindowsRooted(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal) ||
            path.StartsWith("//", StringComparison.Ordinal))
            return true;
        return path.Length >= 3 &&
               char.IsAsciiLetter(path[0]) &&
               path[1] == ':' &&
               path[2] is '\\' or '/';
    }

    private static string ReadRemainingString(Stream stream)
    {
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var value = Encoding.Unicode.GetString(memory.ToArray());
        var terminator = value.IndexOf('\0');
        return terminator >= 0 ? value[..terminator] : value;
    }
}
