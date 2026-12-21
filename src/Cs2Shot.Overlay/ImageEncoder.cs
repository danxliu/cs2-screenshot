using Cs2Shot.Core.Models;
using SkiaSharp;

namespace Cs2Shot.Overlay;

public static class ImageEncoder
{
    public static SKBitmap FromRgbaTopDown(ReadOnlySpan<byte> rgbaPixels, int width, int height)
    {
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var bitmap = new SKBitmap(info);
        var dst = bitmap.GetPixelSpan();
        rgbaPixels.CopyTo(dst);
        return bitmap;
    }

    public static SKBitmap FromRgbaBottomUp(ReadOnlySpan<byte> rgbaPixels, int width, int height)
    {
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var bitmap = new SKBitmap(info);
        var stride = width * 4;
        var dst = bitmap.GetPixelSpan();

        for (var y = 0; y < height; y++)
        {
            var srcRow = rgbaPixels.Slice((height - 1 - y) * stride, stride);
            var dstRow = dst.Slice(y * stride, stride);
            srcRow.CopyTo(dstRow);
        }

        return bitmap;
    }

    public static void Save(SKBitmap bitmap, string outputPath, OutputFormat format, int quality = 92)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var encodedFormat = format switch
        {
            OutputFormat.Png => SKEncodedImageFormat.Png,
            OutputFormat.Jpeg => SKEncodedImageFormat.Jpeg,
            OutputFormat.Webp => SKEncodedImageFormat.Webp,
            _ => SKEncodedImageFormat.Png
        };

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(encodedFormat, Math.Clamp(quality, 1, 100));
        using var stream = File.Open(outputPath, FileMode.Create, FileAccess.Write);
        data.SaveTo(stream);
    }
}
