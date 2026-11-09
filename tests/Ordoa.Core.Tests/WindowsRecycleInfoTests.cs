using System.Buffers.Binary;
using System.Text;
using Ordoa.Core.Util;

namespace Ordoa.Core.Tests;

public sealed class WindowsRecycleInfoTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "ordoa-recycle-info-" + Guid.NewGuid().ToString("N"));

    public WindowsRecycleInfoTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try { Directory.Delete(_directory, true); } catch { /* ignore */ }
    }

    [Fact]
    public void ParsesVersionOneRecord()
    {
        var deletedAt = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var original = @"C:\Users\Alice\Documents\Budget.xlsx";
        var path = WriteInfo("$IAAAAAA.xlsx", version: 1, 104_448, deletedAt, original);

        Assert.True(WindowsRecycleInfo.TryParse(path, out var parsed, out var size, out var parsedDate));
        Assert.Equal(original, parsed);
        Assert.Equal(104_448, size);
        Assert.Equal(deletedAt, parsedDate.UtcDateTime);
    }

    [Fact]
    public void ParsesVersionTwoRecord()
    {
        var deletedAt = new DateTime(2025, 6, 7, 8, 9, 10, DateTimeKind.Utc);
        var original = @"D:\工作\报告 2025.docx";
        var path = WriteInfo("$IBBBBBB.docx", version: 2, 12_345, deletedAt, original);

        Assert.True(WindowsRecycleInfo.TryParse(path, out var parsed, out var size, out var parsedDate));
        Assert.Equal(original, parsed);
        Assert.Equal(12_345, size);
        Assert.Equal(deletedAt, parsedDate.UtcDateTime);
    }

    [Fact]
    public void RejectsTruncatedOrUnrootedRecords()
    {
        var truncated = Path.Combine(_directory, "$ICCCCCC.txt");
        File.WriteAllBytes(truncated, [1, 0, 0, 0]);
        Assert.False(WindowsRecycleInfo.TryParse(truncated, out _, out _, out _));

        var relative = WriteInfo("$IDDDDDD.txt", version: 2, 1, DateTime.UtcNow, "relative.txt");
        Assert.False(WindowsRecycleInfo.TryParse(relative, out _, out _, out _));
    }

    private string WriteInfo(string name, long version, long size, DateTime deletedAt,
        string originalPath)
    {
        var path = Path.Combine(_directory, name);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        Span<byte> header = stackalloc byte[24];
        BinaryPrimitives.WriteInt64LittleEndian(header[..8], version);
        BinaryPrimitives.WriteInt64LittleEndian(header[8..16], size);
        BinaryPrimitives.WriteInt64LittleEndian(header[16..24], deletedAt.ToFileTimeUtc());
        stream.Write(header);

        var bytes = Encoding.Unicode.GetBytes(originalPath);
        if (version == 2)
        {
            Span<byte> length = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(length, originalPath.Length);
            stream.Write(length);
        }

        stream.Write(bytes);
        stream.Write([0, 0]);
        return path;
    }
}
