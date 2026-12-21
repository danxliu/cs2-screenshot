using Cs2Shot.Overlay;
using SkiaSharp;
using Xunit;

namespace Cs2Shot.Tests;

public sealed class FlashOverlayTests
{
    private const int Width = 64;
    private const int Height = 64;

    [Fact]
    public void MaximumFlashIntensityDoesNotMakeTheOverlayOpaque()
    {
        using var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);

        HudOverlay.DrawFlashOverlay(canvas, Width, Height, 1f);

        Assert.InRange(bitmap.GetPixel(Width / 2, Height / 2).Alpha, 1, 254);
    }

    [Fact]
    public void ZeroFlashIntensityDrawsNoPixels()
    {
        using var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);

        HudOverlay.DrawFlashOverlay(canvas, Width, Height, 0f);

        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                Assert.Equal(0, bitmap.GetPixel(x, y).Alpha);
            }
        }
    }

    [Fact]
    public void HigherFlashIntensityIncreasesTheCenterWash()
    {
        using var lowIntensity = DrawFlash(0.2f);
        using var highIntensity = DrawFlash(0.8f);

        var centerX = Width / 2;
        var centerY = Height / 2;
        Assert.True(
            highIntensity.GetPixel(centerX, centerY).Alpha > lowIntensity.GetPixel(centerX, centerY).Alpha,
            "The center wash should become stronger as flash intensity increases.");
    }

    [Fact]
    public void PixelsOutsideTheOverlayRemainTransparent()
    {
        using var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Save();
        canvas.ClipRect(new SKRect(16, 16, 48, 48));
        HudOverlay.DrawFlashOverlay(canvas, Width, Height, 0.6f);
        canvas.Restore();

        Assert.True(bitmap.GetPixel(Width / 2, Height / 2).Alpha > 0);
        Assert.Equal(0, bitmap.GetPixel(4, 4).Alpha);
    }

    private static SKBitmap DrawFlash(float intensity)
    {
        var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        HudOverlay.DrawFlashOverlay(canvas, Width, Height, intensity);
        return bitmap;
    }
}
