using Ordoa.Core.Services;
using SkiaSharp;

namespace Ordoa.Core.Tests;

public sealed class ImageConversionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(),
        "ordoa-images-" + Guid.NewGuid().ToString("N"));

    public ImageConversionTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { /* ignore */ }
    }

    [Fact]
    public async Task ConvertsAndResizesImage()
    {
        var source = Path.Combine(_root, "source.png");
        using (var bitmap = new SKBitmap(100, 50))
        {
            bitmap.Erase(SKColors.CornflowerBlue);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            await using var stream = File.Create(source);
            data.SaveTo(stream);
        }

        var destination = Path.Combine(_root, "output.jpg");
        await ImageConversionService.ConvertAsync(source, destination,
            new ImageConversionOptions(ImageTargetFormat.Jpeg, 80, 20));

        Assert.True(File.Exists(destination));
        using var decoded = SKBitmap.Decode(destination);
        Assert.NotNull(decoded);
        Assert.Equal(20, decoded.Width);
        Assert.Equal(10, decoded.Height);
    }

    [Fact]
    public async Task AppliesExifOrientation()
    {
        var source = Path.Combine(_root, "oriented.jpg");
        using (var bitmap = new SKBitmap(100, 50))
        {
            bitmap.Erase(SKColors.CornflowerBlue);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
            using var raw = new MemoryStream();
            data.SaveTo(raw);
            var bytes = AddExifOrientation(raw.ToArray(), 6);
            await File.WriteAllBytesAsync(source, bytes);
        }

        var destination = Path.Combine(_root, "oriented.png");
        await ImageConversionService.ConvertAsync(source, destination,
            new ImageConversionOptions(ImageTargetFormat.Png));

        using var decoded = SKBitmap.Decode(destination);
        Assert.NotNull(decoded);
        Assert.Equal(50, decoded.Width);
        Assert.Equal(100, decoded.Height);
    }

    [Fact]
    public async Task FailedWriteKeepsExistingDestinationAndCleansTempFiles()
    {
        var source = Path.Combine(_root, "source.jpg");
        using (var bitmap = new SKBitmap(10, 10))
        {
            bitmap.Erase(SKColors.Black);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 80);
            await File.WriteAllBytesAsync(source, data.ToArray());
        }

        var destination = Path.Combine(_root, "occupied");
        Directory.CreateDirectory(destination);
        await Assert.ThrowsAnyAsync<IOException>(() => ImageConversionService.ConvertAsync(source, destination,
            new ImageConversionOptions(ImageTargetFormat.Png)));

        Assert.True(Directory.Exists(destination));
        Assert.DoesNotContain(Directory.EnumerateFiles(_root), path => path.EndsWith(".tmp", StringComparison.Ordinal));
    }

    private static byte[] AddExifOrientation(byte[] jpeg, ushort orientation)
    {
        var tiff = new List<byte> { 0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
            0x01, 0x00,
            0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)orientation, (byte)(orientation >> 8), 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00 };
        var payload = new List<byte> { (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0 };
        payload.AddRange(tiff);
        var length = payload.Count + 2;
        var result = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE1, (byte)(length >> 8), (byte)length };
        result.AddRange(payload);
        result.AddRange(jpeg.Skip(2));
        return result.ToArray();
    }

    [Fact]
    public void BuildOutputPathAvoidsOverwritingSource()
    {
        var source = Path.Combine(_root, "photo.png");
        File.WriteAllBytes(source, []);

        var path = ImageConversionService.BuildOutputPath(source, _root, ImageTargetFormat.Png, "");

        Assert.NotEqual(source, path);
        Assert.Contains("(1)", path);
    }
}
