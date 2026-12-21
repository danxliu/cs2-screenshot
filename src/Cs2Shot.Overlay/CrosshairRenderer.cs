using Cs2Shot.Core.Crosshair;
using Cs2Shot.Core.Models;
using SkiaSharp;

namespace Cs2Shot.Overlay;

public static class CrosshairRenderer
{
    /// <summary>
    /// Draws the CS2 crosshair, authentic grenade lineup reticle (continuous center cross,
    /// no outline, ruler ticks & optional -5x..5x / -5y..5y axis labels), or sniper scope overlay
    /// onto the target SKCanvas.
    /// </summary>
    public static void Draw(
        SKCanvas canvas,
        int width,
        int height,
        CrosshairSpec spec,
        ViewmodelSpec viewmodel)
    {
        if (viewmodel.IsScopedRifle)
        {
            if (viewmodel.IsScoped) DrawSniperScope(canvas, width, height, spec.ResolveConfig().SniperWidth);
            return;
        }

        var config = spec.ResolveConfig();
        var showGrenadeReticle = spec.GrenadeReticle switch
        {
            GrenadeReticleMode.On => true,
            GrenadeReticleMode.Off => false,
            GrenadeReticleMode.Auto => viewmodel.IsGrenade,
            _ => false
        };

        var referenceHeight = config.ReferenceScreenHeight > 0 ? config.ReferenceScreenHeight : 1080;
        var scale = height / (float)referenceHeight;
        var (r, g, b) = config.EffectiveRgb();
        var alpha = config.UseAlpha ? config.Alpha : (byte)255;
        var fillColor = new SKColor(r, g, b, alpha);
        var outlineColor = new SKColor(0, 0, 0, alpha);

        var thickness = Math.Max(1, (int)MathF.Round(config.Thickness * scale));
        var length = Math.Max(0, (int)MathF.Round(config.Size * 2.0f * scale));
        var gap = Math.Max(0, (int)MathF.Round(config.Gap * scale));
        var outline = config.DrawOutline ? Math.Max(0f, config.OutlineThickness) : 0f;

        // Symmetric center box [x0, x0 + thickness) x [y0, y0 + thickness)
        var halfThick = thickness / 2;
        var x0 = (width / 2) - halfThick;
        var y0 = (height / 2) - halfThick;
        var x1 = x0 + thickness;
        var y1 = y0 + thickness;

        if (showGrenadeReticle)
        {
            DrawGrenadeLineupReticle(
                canvas,
                width,
                height,
                x0,
                y0,
                thickness,
                fillColor,
                spec.ShowGrenadeTickLabels);

            if (!spec.KeepUserCrosshair)
            {
                return;
            }
        }

        var rects = new List<SKRectI>(5);

        if (length > 0)
        {
            rects.Add(SKRectI.Create(x0 - gap - length, y0, length, thickness));
            rects.Add(SKRectI.Create(x1 + gap, y0, length, thickness));
            rects.Add(SKRectI.Create(x0, y1 + gap, thickness, length));
            if (!config.TStyle)
            {
                rects.Add(SKRectI.Create(x0, y0 - gap - length, thickness, length));
            }
        }

        if (config.Dot)
        {
            rects.Add(SKRectI.Create(x0, y0, thickness, thickness));
        }

        DrawTwoPass(canvas, rects, outline, fillColor, outlineColor);
    }

    private static void DrawGrenadeLineupReticle(
        SKCanvas canvas,
        int width,
        int height,
        int x0,
        int y0,
        int baseThickness,
        SKColor fillColor,
        bool showLabels)
    {
        // Authentic CS2 grenade lineup reticle:
        // - Thin, crisp, borderless (no outline) continuous horizontal & vertical lines meeting at center with NO gap.
        // - Ruler tick marks along all 4 axes (-5x..-1x, 1x..5x, -5y..-1y, 1y..5y) with subtle half-ticks.
        var lineThick = Math.Max(1, Math.Min(baseThickness, 2));
        var halfLine = lineThick / 2;
        var cx = x0 + (baseThickness / 2);
        var cy = y0 + (baseThickness / 2);
        var lineX = cx - halfLine;
        var lineY = cy - halfLine;

        // Slightly softened opacity when inheriting full opaque color so world detail stays crisp underneath
        var reticleAlpha = (byte)Math.Clamp(fillColor.Alpha * 0.85f, 80, 230);
        var lineColor = new SKColor(fillColor.Red, fillColor.Green, fillColor.Blue, reticleAlpha);
        var minorColor = new SKColor(fillColor.Red, fillColor.Green, fillColor.Blue, (byte)(reticleAlpha * 0.65f));

        using var linePaint = new SKPaint { Color = lineColor, IsAntialias = false, Style = SKPaintStyle.Fill };
        using var minorPaint = new SKPaint { Color = minorColor, IsAntialias = false, Style = SKPaintStyle.Fill };

        // Continuous full-viewport cross — NO center gap, NO outline
        canvas.DrawRect(0, lineY, width, lineThick, linePaint);
        canvas.DrawRect(lineX, 0, lineThick, height, linePaint);

        // Even ruler step based on viewport height (5 major steps fill ~45% of half-height vertically, symmetric in X & Y)
        var stepPx = height * 0.088f;
        var majorHalfTick = Math.Max(5, (int)MathF.Round(height * 0.011f));
        var minorHalfTick = Math.Max(3, (int)MathF.Round(height * 0.006f));
        var labelSize = Math.Max(10f, height * 0.016f);

        using var typeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold);
        using var font = new SKFont(typeface ?? SKTypeface.Default, labelSize);
        using var labelPaint = new SKPaint { Color = lineColor, IsAntialias = true };
        using var shadowPaint = new SKPaint { Color = new SKColor(0, 0, 0, 140), IsAntialias = true };

        for (var i = 1; i <= 5; i++)
        {
            // Half-step minor ticks between major ticks
            var halfOffset = (int)MathF.Round((i - 0.5f) * stepPx);
            if (cx - halfOffset >= 0)
                canvas.DrawRect(cx - halfOffset, cy - minorHalfTick, 1, minorHalfTick * 2 + 1, minorPaint);
            if (cx + halfOffset < width)
                canvas.DrawRect(cx + halfOffset, cy - minorHalfTick, 1, minorHalfTick * 2 + 1, minorPaint);
            if (cy - halfOffset >= 0)
                canvas.DrawRect(cx - minorHalfTick, cy - halfOffset, minorHalfTick * 2 + 1, 1, minorPaint);
            if (cy + halfOffset < height)
                canvas.DrawRect(cx - minorHalfTick, cy + halfOffset, minorHalfTick * 2 + 1, 1, minorPaint);

            // Major ticks at -ix, +ix, -iy, +iy
            var offset = (int)MathF.Round(i * stepPx);

            // -x (left)
            if (cx - offset >= 0)
            {
                canvas.DrawRect(cx - offset, cy - majorHalfTick, 1, majorHalfTick * 2 + 1, linePaint);
                if (showLabels) DrawTickLabel(canvas, $"-{i}x", cx - offset, cy + majorHalfTick + labelSize + 2, SKTextAlign.Center, font, labelPaint, shadowPaint);
            }

            // +x (right)
            if (cx + offset < width)
            {
                canvas.DrawRect(cx + offset, cy - majorHalfTick, 1, majorHalfTick * 2 + 1, linePaint);
                if (showLabels) DrawTickLabel(canvas, $"{i}x", cx + offset, cy + majorHalfTick + labelSize + 2, SKTextAlign.Center, font, labelPaint, shadowPaint);
            }

            // +y (up in CS2 screen ruler)
            if (cy - offset >= 0)
            {
                canvas.DrawRect(cx - majorHalfTick, cy - offset, majorHalfTick * 2 + 1, 1, linePaint);
                if (showLabels) DrawTickLabel(canvas, $"{i}y", cx + majorHalfTick + 5, cy - offset + labelSize * 0.35f, SKTextAlign.Left, font, labelPaint, shadowPaint);
            }

            // -y (down in CS2 screen ruler)
            if (cy + offset < height)
            {
                canvas.DrawRect(cx - majorHalfTick, cy + offset, majorHalfTick * 2 + 1, 1, linePaint);
                if (showLabels) DrawTickLabel(canvas, $"-{i}y", cx + majorHalfTick + 5, cy + offset + labelSize * 0.35f, SKTextAlign.Left, font, labelPaint, shadowPaint);
            }
        }
    }

    private static void DrawTickLabel(
        SKCanvas canvas,
        string text,
        float x,
        float y,
        SKTextAlign align,
        SKFont font,
        SKPaint fill,
        SKPaint shadow)
    {
        canvas.DrawText(text, x + 1, y + 1, align, font, shadow);
        canvas.DrawText(text, x, y, align, font, fill);
    }

    private static void DrawTwoPass(
        SKCanvas canvas,
        List<SKRectI> rects,
        float outline,
        SKColor fillColor,
        SKColor outlineColor)
    {
        if (outline > 0)
        {
            using var outlinePaint = new SKPaint { Color = outlineColor, IsAntialias = outline % 1 != 0, Style = SKPaintStyle.Fill };
            foreach (var r in rects)
            {
                canvas.DrawRect(r.Left - outline, r.Top - outline, r.Width + outline * 2, r.Height + outline * 2, outlinePaint);
            }
        }

        using var fillPaint = new SKPaint { Color = fillColor, IsAntialias = false, Style = SKPaintStyle.Fill };
        foreach (var r in rects)
        {
            canvas.DrawRect(r.Left, r.Top, r.Width, r.Height, fillPaint);
        }
    }

    private static void DrawSniperScope(SKCanvas canvas, int width, int height, int sniperWidth)
    {
        var cx = width * 0.5f;
        var cy = height * 0.5f;
        // Approximate the stationary CS2 scope: clear center, gradual vignette, then a soft black rim.
        var radius = height * 0.424f;
        using var vignette = SKShader.CreateRadialGradient(new SKPoint(cx, cy), radius,
            new SKColor[] { SKColors.Black.WithAlpha(0), SKColors.Black.WithAlpha(0), SKColors.Black.WithAlpha(15),
                SKColors.Black.WithAlpha(45), SKColors.Black.WithAlpha(86), SKColors.Black.WithAlpha(119),
                SKColors.Black.WithAlpha(173), SKColors.Black },
            [0f, 0.45f, 0.63f, 0.78f, 0.93f, 0.955f, 0.977f, 1f], SKShaderTileMode.Clamp);
        using var mask = new SKPaint { Shader = vignette };
        canvas.DrawRect(0, 0, width, height, mask);

        var lineWidth = Math.Max(1, sniperWidth);
        using var linePaint = new SKPaint { Color = SKColors.Black, StrokeWidth = lineWidth, IsAntialias = false };
        canvas.DrawLine(cx - radius, cy, cx + radius, cy, linePaint);
        canvas.DrawLine(cx, cy - radius, cx, cy + radius, linePaint);
    }
}
