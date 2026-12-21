using System.Numerics;

namespace Cs2Shot.Core.Models;

public enum PositionOrigin
{
    Feet,
    Eye
}

public enum PlayerStance
{
    Standing,
    Crouching
}

public enum TeamSide
{
    Ct,
    T
}

public enum ViewmodelActionState
{
    Idle,
    Draw,
    Inspect,
    PullPin
}

public enum GrenadeReticleMode
{
    Auto,
    On,
    Off
}

public enum OutputFormat
{
    Png,
    Jpeg,
    Webp
}

public sealed record CameraSpec
{
    public Vector3 Position { get; init; }
    public PositionOrigin Origin { get; init; } = PositionOrigin.Feet;
    public PlayerStance Stance { get; init; } = PlayerStance.Standing;
    public float DuckAmount { get; init; } // 0 = standing, 1 = fully crouched
    public float Pitch { get; init; }
    public float Yaw { get; init; }
    public float Roll { get; init; }
    /// <summary>Optional vertical FOV override in degrees. Null uses CS2's 90 deg @ 4:3 (~73.74 deg vertical).</summary>
    public float? VerticalFov { get; init; }
    public float NearPlane { get; init; } = 7.0f;
    public float FarPlane { get; init; } = 32768.0f;
}

public sealed record WeaponAppearanceSpec
{
    /// <summary>Reserved for future paint-kit skin support (e.g., "cu_ak47_asiimov").</summary>
    public string? PaintKit { get; init; }
    public float? WearFloat { get; init; }
    public int? PatternSeed { get; init; }
    public IReadOnlyList<string>? Stickers { get; init; }
}

public sealed record ViewmodelSpec
{
    /// <summary>Weapon class name (e.g., "weapon_ak47", "weapon_smokegrenade", "weapon_knife") or "none".</summary>
    public string Item { get; init; } = "none";
    public float Fov { get; init; } = 60.0f;
    public float OffsetX { get; init; } = 1.0f;
    public float OffsetY { get; init; } = 1.0f;
    public float OffsetZ { get; init; } = -1.0f;
    public bool LeftHand { get; init; }
    public ViewmodelActionState State { get; init; } = ViewmodelActionState.Idle;
    public TeamSide Team { get; init; } = TeamSide.T;
    public int ZoomLevel { get; init; } // 0 = hipfire, 1 = first scope, 2 = second scope
    public WeaponAppearanceSpec? Appearance { get; init; }

    public bool IsGrenade =>
        Item.Contains("grenade", StringComparison.OrdinalIgnoreCase)
        || Item.Contains("flashbang", StringComparison.OrdinalIgnoreCase)
        || Item.Contains("molotov", StringComparison.OrdinalIgnoreCase)
        || Item.Contains("incgrenade", StringComparison.OrdinalIgnoreCase)
        || Item.Contains("decoy", StringComparison.OrdinalIgnoreCase);

    internal string WeaponName => Item.StartsWith("weapon_", StringComparison.OrdinalIgnoreCase) ? Item[7..] : Item;

    public bool IsScopedRifle =>
        WeaponName.Equals("awp", StringComparison.OrdinalIgnoreCase)
        || WeaponName.Equals("ssg08", StringComparison.OrdinalIgnoreCase)
        || WeaponName.Equals("scar20", StringComparison.OrdinalIgnoreCase)
        || WeaponName.Equals("g3sg1", StringComparison.OrdinalIgnoreCase);

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsScoped => IsScopedRifle && ZoomLevel > 0;
}

public sealed record LayerToggles
{
    public bool ShowViewmodel { get; init; } = true;
    public bool ShowCrosshair { get; init; } = true;
    public bool ShowHud { get; init; }
    /// <summary>Reserved for v1.1 world player model rendering from demo snapshots.</summary>
    public bool ShowPlayers { get; init; }
    /// <summary>Reserved for v1.1 smoke/molotov/projectile proxy rendering from demo snapshots.</summary>
    public bool ShowUtility { get; init; }
    public bool ShowFlashOverlay { get; init; } = true;
}

public sealed record DemoSelector
{
    public required string Path { get; init; }
    public int? Tick { get; init; }
    public double? TimeSeconds { get; init; }
    public int? Round { get; init; }
    public float? RoundTimeSeconds { get; init; }
    public string? Player { get; init; }
}

public sealed record QualitySpec
{
    public bool EnableShadows { get; init; } = true;
    public int ShadowMapSize { get; init; } = 2048;
    public int MsaaSamples { get; init; } = 4;
    public bool EnableFog { get; init; } = true;
    public bool EnablePostProcess { get; init; } = true;
    public bool EnableParticles { get; init; } = true;
    public bool EnableSkybox { get; init; } = true;
}

public sealed record OutputSpec
{
    public required string Path { get; init; }
    public int Width { get; init; } = 1920;
    public int Height { get; init; } = 1080;
    public OutputFormat Format { get; init; } = OutputFormat.Png;
    public int Quality { get; init; } = 92;
    public bool WriteMetadataSidecar { get; init; }
    public bool DebugWatermark { get; init; }
}

public sealed record RenderRequest
{
    public string? Map { get; init; }
    public string? AssetsPath { get; init; }
    public CameraSpec Camera { get; init; } = new();
    public ViewmodelSpec Viewmodel { get; init; } = new();
    public Crosshair.CrosshairSpec Crosshair { get; init; } = new();
    public LayerToggles Layers { get; init; } = new();
    public DemoSelector? Demo { get; init; }
    public QualitySpec Quality { get; init; } = new();
    public required OutputSpec Output { get; init; }
}
