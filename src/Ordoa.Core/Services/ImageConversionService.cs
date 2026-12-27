using Ordoa.Core.Localization;
using SkiaSharp;

namespace Ordoa.Core.Services;

public enum ImageTargetFormat
{
    Jpeg,
    Png,
    WebP,
}

public sealed record ImageConversionOptions(
    ImageTargetFormat Format,
    int Quality = 85,
    int MaxDimension = 0,
    string Suffix = "");

public static class ImageConversionService
{
    public static string ExtensionFor(ImageTargetFormat format) => format switch
    {
        ImageTargetFormat.Png => ".png",
        ImageTargetFormat.WebP => ".webp",
        _ => ".jpg",
    };

    public static string BuildOutputPath(string sourcePath, string outputDirectory, ImageTargetFormat format,
        string suffix)
    {
        var name = Path.GetFileNameWithoutExtension(sourcePath) + (suffix ?? string.Empty) +
                   ExtensionFor(format);
        var candidate = Path.Combine(outputDirectory, name);
        if (!string.Equals(Path.GetFullPath(candidate), Path.GetFullPath(sourcePath),
                StringComparison.Ordinal) && !File.Exists(candidate))
            return candidate;

        for (var i = 1; i < 10_000; i++)
        {
            candidate = Path.Combine(outputDirectory,
                $"{Path.GetFileNameWithoutExtension(sourcePath)}{suffix} ({i}){ExtensionFor(format)}");
            if (!File.Exists(candidate))
                return candidate;
        }

        return Path.Combine(outputDirectory,
            $"{Path.GetFileNameWithoutExtension(sourcePath)}{suffix}-{Guid.NewGuid():N}{ExtensionFor(format)}");
    }

    public static Task<string> ConvertAsync(string sourcePath, string destinationPath,
        ImageConversionOptions options, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var input = new SKFileStream(sourcePath);
            using var codec = SKCodec.Create(input)
                ?? throw new InvalidOperationException(L10n.T("无法读取图片"));
            var maxDimension = Math.Max(0, options.MaxDimension);
            var sourceInfo = codec.Info;
            var targetInfo = sourceInfo;
            if (maxDimension > 0)
            {
                var decodeScale = Math.Min(1f,
                    (float)maxDimension / Math.Max(sourceInfo.Width, sourceInfo.Height));
                if (decodeScale < 1f)
                {
                    var scaled = codec.GetScaledDimensions(decodeScale);
                    if (scaled.Width > 0 && scaled.Height > 0 &&
                        scaled.Width < sourceInfo.Width && scaled.Height < sourceInfo.Height)
                    {
                        targetInfo = new SKImageInfo(scaled.Width, scaled.Height,
                            sourceInfo.ColorType, sourceInfo.AlphaType);
                    }
                }
            }
            using var bitmap = new SKBitmap(targetInfo);
            var result = codec.GetPixels(bitmap.Info, bitmap.GetPixels());
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
                throw new InvalidOperationException(L10n.T("无法解码图片"));
            cancellationToken.ThrowIfCancellationRequested();

            SKBitmap? oriented = null;
            SKBitmap? resized = null;
            try
            {
                var orientedSource = bitmap;
                if (codec.EncodedOrigin != SKEncodedOrigin.TopLeft)
                {
                    oriented = Orient(bitmap, codec.EncodedOrigin);
                    orientedSource = oriented;
                }

                var scale = maxDimension > 0
                    ? Math.Min(1d, maxDimension / (double)Math.Max(orientedSource.Width, orientedSource.Height))
                    : 1d;
                var source = orientedSource;
                if (scale < 1d)
                {
                    var width = Math.Max(1, (int)Math.Round(orientedSource.Width * scale));
                    var height = Math.Max(1, (int)Math.Round(orientedSource.Height * scale));
                    resized = orientedSource.Resize(
                        new SKImageInfo(width, height, orientedSource.ColorType, orientedSource.AlphaType),
                        new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                    if (resized is not null)
                        source = resized;
                }

                using var image = SKImage.FromBitmap(source);
                using var data = image.Encode(ToFormat(options.Format), Math.Clamp(options.Quality, 1, 100));
                if (data is null)
                    throw new InvalidOperationException(L10n.T("无法编码图片"));

                var fullDestination = Path.GetFullPath(destinationPath);
                var directory = Path.GetDirectoryName(fullDestination)!;
                Directory.CreateDirectory(directory);
                var temp = Path.Combine(directory,
                    "." + Path.GetFileName(fullDestination) + "." + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write,
                               FileShare.None))
                    {
                        data.SaveTo(output);
                        output.Flush(flushToDisk: true);
                    }
                    File.Move(temp, fullDestination, overwrite: true);
                }
                catch
                {
                    try { File.Delete(temp); } catch { /* best effort */ }
                    throw;
                }
                return destinationPath;
            }
            finally
            {
                resized?.Dispose();
                oriented?.Dispose();
            }
        }, cancellationToken);
    }

    private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or
            SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var width = swap ? source.Height : source.Width;
        var height = swap ? source.Width : source.Height;
        var target = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888,
            SKAlphaType.Premul));

        using var canvas = new SKCanvas(target);
        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, source.Width, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, source.Width, 0, -1, source.Height, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, source.Height, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, source.Height, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, source.Height, -1, 0, source.Width, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, source.Width, 0, 0, 1),
            _ => SKMatrix.CreateIdentity(),
        };
        canvas.SetMatrix(matrix);
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawBitmap(source, 0, 0, paint);
        return target;
    }

    private static SKEncodedImageFormat ToFormat(ImageTargetFormat format) => format switch
    {
        ImageTargetFormat.Png => SKEncodedImageFormat.Png,
        ImageTargetFormat.WebP => SKEncodedImageFormat.Webp,
        _ => SKEncodedImageFormat.Jpeg,
    };
}
