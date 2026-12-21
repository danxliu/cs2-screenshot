using Cs2Shot.Core.Models;
using SkiaSharp;

namespace Cs2Shot.Overlay;

public static class HudOverlay
{
    public static void DrawBuildWatermark(SKCanvas canvas, int width, int height, string label)
    {
        using var font = new SKFont(SKTypeface.Default, Math.Max(10f, height / 54f));
        using var paint = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, 165) };
        var padding = font.Size * 0.4f;
        var boxWidth = font.MeasureText(label) + padding * 2;
        var boxHeight = font.Size + padding * 2;
        using var restore = new SKAutoCanvasRestore(canvas);
        canvas.Translate(width, 0);
        canvas.Scale(Math.Min(1f, Math.Min(width / (boxWidth + padding), height / (boxHeight + padding))));
        canvas.DrawRect(-boxWidth - padding, padding, boxWidth, boxHeight, paint);
        paint.Color = SKColors.White;
        canvas.DrawText(label, -padding * 2, font.Size + padding * 1.75f, SKTextAlign.Right, font, paint);
    }

    public static void DrawFlashOverlay(SKCanvas canvas, int width, int height, float flashAlpha)
    {
        var clamped = Math.Clamp(flashAlpha, 0.0f, 1.0f);
        if (clamped <= 0.005f)
        {
            return;
        }

        using var paint = new SKPaint
        {
            Color = new SKColor(255, 255, 255, (byte)(clamped * 255)),
            Style = SKPaintStyle.Fill
        };
        canvas.DrawRect(0, 0, width, height, paint);
    }

    public static void DrawMinimalHud(SKCanvas canvas, int width, int height, RenderStateSnapshot snapshot)
    {
        var scale = height / 1080.0f;
        var pad = 20.0f * scale;

        using var bgPaint = new SKPaint
        {
            Color = new SKColor(12, 14, 18, 170),
            IsAntialias = true,
            Style = SKPaintStyle.Fill
        };

        using var font = new SKFont(SKTypeface.Default, 18.0f * scale);
        using var smallFont = new SKFont(SKTypeface.Default, 14.0f * scale);
        using var textPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var mutedPaint = new SKPaint { Color = new SKColor(190, 200, 215), IsAntialias = true };

        // Top-left compact metadata pill (map, tick/player, exact position & angle)
        var title = snapshot.Tick.HasValue
            ? $"{snapshot.MapName}  |  tick {snapshot.Tick.Value}  |  {snapshot.PlayerName ?? "player"}"
            : $"{snapshot.MapName}  |  {snapshot.Viewmodel.Item}";

        var pos = snapshot.Camera.Position;
        var coords = FormattableString.Invariant($"pos {pos.X:F1} {pos.Y:F1} {pos.Z:F1}  |  ang {snapshot.Camera.Pitch:F2} {snapshot.Camera.Yaw:F2} {snapshot.Camera.Roll:F2}");

        var boxW = Math.Max(font.MeasureText(title), smallFont.MeasureText(coords)) + 28.0f * scale;
        var boxH = 56.0f * scale;
        using var topRect = new SKRoundRect(new SKRect(pad, pad, pad + boxW, pad + boxH), 8.0f * scale);
        canvas.DrawRoundRect(topRect, bgPaint);
        canvas.DrawText(title, pad + 14.0f * scale, pad + 24.0f * scale, SKTextAlign.Left, font, textPaint);
        canvas.DrawText(coords, pad + 14.0f * scale, pad + 44.0f * scale, SKTextAlign.Left, smallFont, mutedPaint);

        // Bottom-left health/armor bar when available (demo renders)
        if (snapshot.Health.HasValue)
        {
            var hpText = $"HP {snapshot.Health.Value}";
            var armorText = snapshot.Armor.HasValue ? $"  |  AR {snapshot.Armor.Value}{(snapshot.HasHelmet == true ? " (H)" : "")}" : string.Empty;
            var status = hpText + armorText;
            var statusW = font.MeasureText(status) + 28.0f * scale;
            var statusH = 38.0f * scale;
            using var bottomRect = new SKRoundRect(new SKRect(pad, height - pad - statusH, pad + statusW, height - pad), 8.0f * scale);
            canvas.DrawRoundRect(bottomRect, bgPaint);
            canvas.DrawText(status, pad + 14.0f * scale, height - pad - 13.0f * scale, SKTextAlign.Left, font, textPaint);
        }

        // Bottom-right ammo readout when available
        if (snapshot.AmmoInClip.HasValue)
        {
            var ammoText = snapshot.AmmoReserve.HasValue
                ? $"{snapshot.AmmoInClip.Value} / {snapshot.AmmoReserve.Value}"
                : $"{snapshot.AmmoInClip.Value}";
            var ammoW = font.MeasureText(ammoText) + 28.0f * scale;
            var ammoH = 38.0f * scale;
            using var rect = new SKRoundRect(
                new SKRect(width - pad - ammoW, height - pad - ammoH, width - pad, height - pad),
                8.0f * scale);
            canvas.DrawRoundRect(rect, bgPaint);
            canvas.DrawText(ammoText, width - pad - ammoW + 14.0f * scale, height - pad - 13.0f * scale, SKTextAlign.Left, font, textPaint);
        }
    }
}
