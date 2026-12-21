using Cs2Shot.Core.Models;

namespace Cs2Shot.Core.Crosshair;

public enum CrosshairStyle
{
    Default = 0,
    DefaultStatic = 1,
    Classic = 2,
    ClassicDynamic = 3,
    ClassicStatic = 4,
    Legacy = 5
}

public sealed record CrosshairConfig
{
    public CrosshairStyle Style { get; init; } = CrosshairStyle.ClassicStatic;
    public float Size { get; init; } = 2.0f;
    public float Thickness { get; init; } = 1.0f;
    public float Gap { get; init; } = -2.0f;
    public bool DrawOutline { get; init; } = true;
    public float OutlineThickness { get; init; } = 1.0f;
    public bool Dot { get; init; }
    public bool TStyle { get; init; }
    public bool UseWeaponValue { get; init; }
    public int ColorIndex { get; init; } = 1; // 1 = green, 5 = custom RGB
    public byte ColorR { get; init; } = 0;
    public byte ColorG { get; init; } = 255;
    public byte ColorB { get; init; } = 0;
    public bool UseAlpha { get; init; } = true;
    public byte Alpha { get; init; } = 255;
    public float FixedCrosshairGap { get; init; } = 3.0f;
    public int SniperWidth { get; init; } = 1;
    public bool FollowRecoil { get; init; }
    public int ReferenceScreenHeight { get; init; } = 1080;

    public (byte R, byte G, byte B) EffectiveRgb() => ColorIndex switch
    {
        0 => (250, 50, 50),   // Red
        1 => (50, 250, 50),   // Green
        2 => (250, 250, 50),  // Yellow
        3 => (50, 50, 250),   // Blue
        4 => (50, 250, 250),  // Cyan
        5 => (ColorR, ColorG, ColorB),
        _ => (ColorR, ColorG, ColorB)
    };
}

public sealed record CrosshairSpec
{
    /// <summary>Optional current CS2 share code (dash-free CS... format).</summary>
    public string? ShareCode { get; init; }
    public CrosshairConfig Config { get; init; } = new();
    public GrenadeReticleMode GrenadeReticle { get; init; } = GrenadeReticleMode.Auto;
    /// <summary>Whether to keep the regular user crosshair visible on top of the grenade lineup reticle.</summary>
    public bool KeepUserCrosshair { get; init; }
    /// <summary>Whether to draw axis ruler labels (-5x..5x, -5y..5y) on the grenade lineup reticle ticks.</summary>
    public bool ShowGrenadeTickLabels { get; init; } = true;

    public CrosshairConfig ResolveConfig()
    {
        if (!string.IsNullOrWhiteSpace(ShareCode))
        {
            return CrosshairShareCode.Decode(ShareCode);
        }

        return Config;
    }
}
