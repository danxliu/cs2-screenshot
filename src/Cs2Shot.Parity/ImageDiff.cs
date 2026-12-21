using SkiaSharp;

namespace Cs2Shot.Parity;

public sealed record ImageDiffMetrics
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required double Mae { get; init; }       // Mean Absolute Error [0..255]
    public required double Rmse { get; init; }      // Root Mean Squared Error [0..255]
    public required double PsnrDb { get; init; }    // Peak Signal-to-Noise Ratio (dB)
    public required double Ssim { get; init; }      // Luminance-based SSIM [-1..1]
}

public static class ImageDiff
{
    public static ImageDiffMetrics Compare(SKBitmap a, SKBitmap b, string? heatmapOutputPath = null)
    {
        if (a.Width != b.Width || a.Height != b.Height)
        {
            throw new ArgumentException($"Image dimensions must match ({a.Width}x{a.Height} vs {b.Width}x{b.Height}).");
        }

        var w = a.Width;
        var h = a.Height;
        var pixelCount = (long)w * h;

        double sumAbs = 0;
        double sumSq = 0;

        // Global luminance SSIM statistics
        double sumX = 0, sumY = 0;
        double sumX2 = 0, sumY2 = 0, sumXY = 0;

        SKBitmap? diffMap = heatmapOutputPath is not null
            ? new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul)
            : null;

        try
        {
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var ca = a.GetPixel(x, y);
                    var cb = b.GetPixel(x, y);

                    var dr = Math.Abs(ca.Red - cb.Red);
                    var dg = Math.Abs(ca.Green - cb.Green);
                    var db = Math.Abs(ca.Blue - cb.Blue);

                    sumAbs += (dr + dg + db) / 3.0;
                    sumSq += (dr * dr + dg * dg + db * db) / 3.0;

                    var la = 0.2126 * ca.Red + 0.7152 * ca.Green + 0.0722 * ca.Blue;
                    var lb = 0.2126 * cb.Red + 0.7152 * cb.Green + 0.0722 * cb.Blue;
                    sumX += la;
                    sumY += lb;
                    sumX2 += la * la;
                    sumY2 += lb * lb;
                    sumXY += la * lb;

                    if (diffMap is not null)
                    {
                        var mag = (byte)Math.Clamp((dr + dg + db) * 2 / 3, 0, 255);
                        diffMap.SetPixel(x, y, new SKColor(mag, (byte)(255 - mag), 40, 255));
                    }
                }
            }

            if (diffMap is not null && heatmapOutputPath is not null)
            {
                Overlay.ImageEncoder.Save(diffMap, heatmapOutputPath, Core.Models.OutputFormat.Png);
            }
        }
        finally
        {
            diffMap?.Dispose();
        }

        var mae = sumAbs / pixelCount;
        var mse = sumSq / pixelCount;
        var rmse = Math.Sqrt(mse);
        var psnr = mse <= 1e-12 ? double.PositiveInfinity : 20.0 * Math.Log10(255.0 / rmse);

        var muX = sumX / pixelCount;
        var muY = sumY / pixelCount;
        var varX = Math.Max(0.0, sumX2 / pixelCount - muX * muX);
        var varY = Math.Max(0.0, sumY2 / pixelCount - muY * muY);
        var covXY = sumXY / pixelCount - muX * muY;

        const double c1 = 6.5025;   // (0.01 * 255)^2
        const double c2 = 58.5225;  // (0.03 * 255)^2
        var ssim = ((2.0 * muX * muY + c1) * (2.0 * covXY + c2))
                   / ((muX * muX + muY * muY + c1) * (varX + varY + c2));

        return new ImageDiffMetrics
        {
            Width = w,
            Height = h,
            Mae = mae,
            Rmse = rmse,
            PsnrDb = psnr,
            Ssim = ssim
        };
    }
}
