using System.Text.Json.Serialization;
using SkiaSharp;

namespace Cs2Shot.Parity;

public sealed record ImageDiffMetrics
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required double Mae { get; init; }       // Mean Absolute Error [0..255]
    public required double Rmse { get; init; }      // Root Mean Squared Error [0..255]
    [JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)]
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

        if (pixelCount == 0) throw new ArgumentException("Cannot compare empty images.");
        var ssim = new WindowedSsim(w, h);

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
                    ssim.SetPixel(x, la, lb);

                    if (diffMap is not null)
                    {
                        var mag = (byte)Math.Clamp((dr + dg + db) * 2 / 3, 0, 255);
                        diffMap.SetPixel(x, y, new SKColor(mag, (byte)(255 - mag), 40, 255));
                    }
                }
                ssim.FinishRow(y);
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

        return new ImageDiffMetrics
        {
            Width = w,
            Height = h,
            Mae = mae,
            Rmse = rmse,
            PsnrDb = psnr,
            Ssim = ssim.Mean
        };
    }

    // Separable 11x11 Gaussian, sigma 1.5. Keep only the rows needed for the next window.
    private sealed class WindowedSsim
    {
        private readonly double[] weights;
        private readonly Moments[] row;
        private readonly Moments[][] history;
        private double total;
        private long count;
        public double Mean => total / count;

        public WindowedSsim(int width, int height)
        {
            var radius = Math.Min(5, (Math.Min(width, height) - 1) / 2);
            weights = Enumerable.Range(-radius, 2 * radius + 1).Select(i => Math.Exp(-i * i / 4.5)).ToArray();
            var sum = weights.Sum();
            for (var i = 0; i < weights.Length; i++) weights[i] /= sum;
            row = new Moments[width];
            history = weights.Select(_ => new Moments[width - 2 * radius]).ToArray();
        }

        public void SetPixel(int x, double a, double b) => row[x] = new(a, b, a * a, b * b, a * b);

        public void FinishRow(int y)
        {
            var n = weights.Length;
            var filtered = history[y % n];
            for (var x = 0; x < filtered.Length; x++)
            {
                var horizontal = new Moments();
                for (var i = 0; i < n; i++) horizontal.Add(row[x + i], weights[i]);
                filtered[x] = horizontal;
                if (y < n - 1) continue;

                var window = new Moments();
                for (var i = 0; i < n; i++) window.Add(history[(y + 1 + i) % n][x], weights[i]);
                total += window.Similarity();
                count++;
            }
        }

        private record struct Moments(double A, double B, double AA, double BB, double AB)
        {
            public void Add(in Moments p, double weight)
            {
                A += weight * p.A;
                B += weight * p.B;
                AA += weight * p.AA;
                BB += weight * p.BB;
                AB += weight * p.AB;
            }

            public readonly double Similarity()
            {
                const double c1 = 6.5025, c2 = 58.5225;
                var luminance = (2 * A * B + c1) / (A * A + B * B + c1);
                var contrast = (2 * (AB - A * B) + c2) / (AA - A * A + (BB - B * B) + c2);
                return Math.Clamp(luminance * contrast, -1, 1);
            }
        }
    }
}
