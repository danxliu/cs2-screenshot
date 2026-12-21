using SkiaSharp;

namespace Cs2Shot.Overlay;

/// <summary>Optional visual settings for the flash wash and centered eye symbol.</summary>
/// <remarks>
/// <see cref="ShowSymbol"/> controls symbol visibility;
/// <see cref="SymbolOpacity"/> is a multiplier in [0, 1]; and
/// <see cref="SymbolScale"/> is eye width as a fraction of the smaller viewport dimension.
/// </remarks>
public sealed record FlashOverlayOptions
{
    public bool ShowSymbol { get; init; } = true;

    public float SymbolOpacity { get; init; } = 0.72f;

    public float SymbolScale { get; init; } = 0.16f;
}

/// <summary>
/// Draws a translucent flash effect without modifying the canvas state or input values.
/// </summary>
public static class FlashOverlay
{
    private static readonly FlashOverlayOptions DefaultOptions = new();

    /// <summary>
    /// Draws a white flash wash and, optionally, a centered blind-eye symbol.
    /// Intensity is normalized to [0, 1]. The wash is capped at 35% opacity.
    /// </summary>
    public static void Draw(
        SKCanvas canvas,
        int width,
        int height,
        float intensity,
        FlashOverlayOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        options ??= DefaultOptions;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var flash = ClampFinite(intensity, 0f, 1f);
        if (flash <= 0f)
        {
            return;
        }

        var washAlpha = ToAlpha(flash * 0.35f);
        using (var washPaint = new SKPaint
        {
            Color = new SKColor(255, 255, 255, washAlpha),
            Style = SKPaintStyle.Fill
        })
        {
            canvas.DrawRect(0, 0, width, height, washPaint);
        }

        if (!options.ShowSymbol)
        {
            return;
        }

        var symbolOpacity = ClampFinite(options.SymbolOpacity, 0f, 1f);
        var scale = ClampFinite(options.SymbolScale, 0f, 0.5f);
        var symbolAlpha = ToAlpha(flash * symbolOpacity);
        if (scale <= 0f || symbolAlpha == 0)
        {
            return;
        }

        var size = Math.Min(width, height) * scale;
        var halfWidth = size * 0.5f;
        var halfHeight = size * 0.29f;
        var centerX = width * 0.5f;
        var centerY = height * 0.5f;
        var left = centerX - halfWidth;
        var right = centerX + halfWidth;
        var top = centerY - halfHeight;
        var bottom = centerY + halfHeight;

        // A softly translucent dark mark remains legible over the white flash wash.
        var color = new SKColor(28, 31, 38, symbolAlpha);
        using var eyePaint = new SKPaint
        {
            Color = color,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            StrokeWidth = Math.Max(1f, size * 0.075f)
        };
        using var fillPaint = new SKPaint
        {
            Color = color,
            IsAntialias = true,
            Style = SKPaintStyle.Fill
        };
        using var eyePathBuilder = new SKPathBuilder();
        eyePathBuilder.MoveTo(left, centerY);
        eyePathBuilder.CubicTo(left + halfWidth * 0.45f, top, right - halfWidth * 0.45f, top, right, centerY);
        eyePathBuilder.CubicTo(right - halfWidth * 0.45f, bottom, left + halfWidth * 0.45f, bottom, left, centerY);
        using var eyePath = eyePathBuilder.Detach();
        canvas.DrawPath(eyePath, eyePaint);

        var pupilRadius = halfHeight * 0.36f;
        canvas.DrawCircle(centerX, centerY, pupilRadius, fillPaint);

        // The slash makes the icon read as a blinded/obscured eye.
        canvas.DrawLine(left + size * 0.16f, bottom + size * 0.15f,
            right - size * 0.16f, top - size * 0.15f, eyePaint);
    }

    private static float ClampFinite(float value, float min, float max)
    {
        return float.IsFinite(value) ? Math.Clamp(value, min, max) : 0f;
    }

    private static byte ToAlpha(float opacity)
    {
        return (byte)Math.Clamp((int)MathF.Round(opacity * byte.MaxValue), 0, byte.MaxValue);
    }
}
