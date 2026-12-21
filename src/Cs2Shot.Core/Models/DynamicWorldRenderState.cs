using System.Collections.ObjectModel;
using System.Numerics;

namespace Cs2Shot.Core.Models;

/// <summary>
/// Parser-independent render contracts for dynamic world objects at a single snapshot. All
/// coordinates and orientation values are detached scalar values; the model item is a normalized
/// CS item identifier (for example, <c>weapon_ak47</c>), not a parser entity or asset handle.
/// </summary>
public sealed class DynamicWorldRenderState
{
    private DynamicWorldRenderState(
        IReadOnlyList<ProjectileRenderState> projectiles,
        IReadOnlyList<DroppedWeaponRenderState> droppedWeapons,
        IReadOnlyList<PlantedC4RenderState> plantedC4)
    {
        Projectiles = projectiles;
        DroppedWeapons = droppedWeapons;
        PlantedC4 = plantedC4;
    }

    public IReadOnlyList<ProjectileRenderState> Projectiles { get; }
    public IReadOnlyList<DroppedWeaponRenderState> DroppedWeapons { get; }
    public IReadOnlyList<PlantedC4RenderState> PlantedC4 { get; }

    /// <summary>Maps the detached utility snapshot into normalized dynamic-object contracts.</summary>
    public static DynamicWorldRenderState FromSnapshot(UtilitySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return new DynamicWorldRenderState(
            Array.AsReadOnly((snapshot.InFlightProjectiles ?? Array.Empty<UtilityProjectileState>())
                .Select(ProjectileRenderState.FromSnapshot).ToArray()),
            Array.AsReadOnly((snapshot.DroppedWeapons ?? Array.Empty<DroppedWeaponState>())
                .Select(DroppedWeaponRenderState.FromSnapshot).ToArray()),
            Array.AsReadOnly((snapshot.PlantedC4 ?? Array.Empty<PlantedC4State>())
                .Select(PlantedC4RenderState.FromSnapshot).ToArray()));
    }

    /// <summary>
    /// Resolves an inventory item's normalized model item. A valid normalized item string takes
    /// precedence, with the definition index used as a safe fallback.
    /// </summary>
    public static string ResolvePlayerWeaponItem(PlayerWeaponSnapshot? weapon)
    {
        if (weapon is null)
        {
            return "none";
        }

        var item = NormalizeItemName(weapon.Item);
        if (item != "none")
        {
            return item;
        }

        return weapon.DefinitionIndex is { } definitionIndex
            ? ResolveItemDefinition(definitionIndex)
            : "none";
    }

    /// <summary>Finds the active inventory item, falling back to the snapshot's active item name.</summary>
    public static string ResolveActivePlayerWeaponItem(PlayerSnapshot? player)
    {
        if (player is null)
        {
            return "none";
        }

        var activeWeapon = (player.Weapons ?? Array.Empty<PlayerWeaponSnapshot>())
            .FirstOrDefault(weapon => weapon is not null && weapon.IsActive);
        var item = ResolvePlayerWeaponItem(activeWeapon);
        return item != "none" ? item : NormalizeItemName(player.ActiveWeapon);
    }

    internal static string ResolveItemDefinition(ushort definitionIndex) =>
        ItemDefinitionItems.TryGetValue(definitionIndex, out var item) ? item : "none";

    internal static Vector3 SanitizeVector(Vector3 value) => new(
        SanitizeCoordinate(value.X),
        SanitizeCoordinate(value.Y),
        SanitizeCoordinate(value.Z));

    internal static float SanitizeAge(float value) =>
        float.IsFinite(value) && value >= 0f ? MathF.Min(value, MaximumTimingSeconds) : 0f;

    internal static float SanitizeTiming(float value) =>
        float.IsFinite(value) && value >= 0f ? MathF.Min(value, MaximumTimingSeconds) : 0f;

    internal static float SanitizeAlpha(float value) =>
        float.IsFinite(value) ? System.Math.Clamp(value, 0f, 1f) : 0f;

    private static string NormalizeItemName(string? item)
    {
        if (string.IsNullOrWhiteSpace(item))
        {
            return "none";
        }

        var normalized = item.Trim().ToLowerInvariant();
        if (!normalized.StartsWith("weapon_", StringComparison.Ordinal) ||
            normalized.Length == "weapon_".Length ||
            normalized.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
        {
            return "none";
        }

        return normalized;
    }

    private static float SanitizeCoordinate(float value) =>
        float.IsFinite(value) ? System.Math.Clamp(value, -MaximumWorldCoordinate, MaximumWorldCoordinate) : 0f;

    private const float MaximumWorldCoordinate = 10_000_000f;
    private const float MaximumTimingSeconds = 1_000_000f;

    // Item definition indices follow the normalized names used by PlayerSnapshot inventory mapping.
    private static readonly IReadOnlyDictionary<ushort, string> ItemDefinitionItems =
        new ReadOnlyDictionary<ushort, string>(new Dictionary<ushort, string>
        {
            [1] = "weapon_deagle", [2] = "weapon_elite", [3] = "weapon_fiveseven", [4] = "weapon_glock",
            [7] = "weapon_ak47", [8] = "weapon_aug", [9] = "weapon_awp", [10] = "weapon_famas",
            [11] = "weapon_g3sg1", [13] = "weapon_galilar", [14] = "weapon_m249", [16] = "weapon_m4a1",
            [17] = "weapon_mac10", [19] = "weapon_p90", [23] = "weapon_mp5sd", [24] = "weapon_ump45",
            [25] = "weapon_xm1014", [26] = "weapon_bizon", [27] = "weapon_mag7", [28] = "weapon_negev",
            [29] = "weapon_sawedoff", [30] = "weapon_tec9", [31] = "weapon_taser", [32] = "weapon_hkp2000",
            [33] = "weapon_mp7", [34] = "weapon_mp9", [35] = "weapon_nova", [36] = "weapon_p250",
            [38] = "weapon_scar20", [39] = "weapon_sg556", [40] = "weapon_ssg08", [41] = "weapon_knife",
            [42] = "weapon_knife", [43] = "weapon_flashbang", [44] = "weapon_hegrenade", [45] = "weapon_smokegrenade",
            [46] = "weapon_molotov", [47] = "weapon_decoy", [48] = "weapon_incgrenade", [49] = "weapon_c4",
            [59] = "weapon_knife", [60] = "weapon_m4a1_silencer", [61] = "weapon_usp_silencer",
            [63] = "weapon_cz75a", [64] = "weapon_revolver",
            [500] = "weapon_knife", [503] = "weapon_knife", [505] = "weapon_knife", [506] = "weapon_knife",
            [507] = "weapon_knife", [508] = "weapon_knife", [509] = "weapon_knife", [512] = "weapon_knife",
            [514] = "weapon_knife", [515] = "weapon_knife", [516] = "weapon_knife", [517] = "weapon_knife",
            [518] = "weapon_knife", [519] = "weapon_knife", [520] = "weapon_knife", [521] = "weapon_knife",
            [522] = "weapon_knife", [523] = "weapon_knife", [525] = "weapon_knife", [526] = "weapon_knife"
        });
}

/// <summary>Normalized rendering contract for an in-flight utility projectile.</summary>
public sealed record ProjectileRenderState
{
    private ProjectileRenderState(
        uint entityId,
        UtilityKind kind,
        string modelItem,
        Vector3 position,
        Vector3 velocity,
        Vector3? orientation,
        float ageSeconds,
        uint? detonationServerTick,
        float? detonationGameTimeSeconds,
        bool isActive)
    {
        EntityId = entityId;
        Kind = kind;
        ModelItem = modelItem;
        Position = position;
        Velocity = velocity;
        Orientation = orientation;
        AgeSeconds = ageSeconds;
        DetonationServerTick = detonationServerTick;
        DetonationGameTimeSeconds = detonationGameTimeSeconds;
        IsActive = isActive;
        Alpha = isActive ? 1f : 0f;
    }

    public uint EntityId { get; }
    public UtilityKind Kind { get; }
    public string ModelItem { get; }
    public Vector3 Position { get; }
    /// <summary>Initial throw velocity supplied by the parser snapshot; current velocity is unavailable.</summary>
    public Vector3 Velocity { get; }
    /// <summary>Pitch, yaw, roll in degrees derived from velocity, or null when direction is unknown.</summary>
    public Vector3? Orientation { get; }
    public float AgeSeconds { get; }
    public uint? DetonationServerTick { get; }
    public float? DetonationGameTimeSeconds { get; }
    public bool IsActive { get; }
    public float Alpha { get; }

    internal static ProjectileRenderState FromSnapshot(UtilityProjectileState snapshot)
    {
        var item = snapshot.Kind switch
        {
            UtilityKind.Smoke => "weapon_smokegrenade",
            UtilityKind.Molotov => "weapon_molotov",
            UtilityKind.Incendiary => "weapon_incgrenade",
            UtilityKind.Flashbang => "weapon_flashbang",
            UtilityKind.HeGrenade => "weapon_hegrenade",
            UtilityKind.Decoy => "weapon_decoy",
            _ => "none"
        };
        var velocity = DynamicWorldRenderState.SanitizeVector(snapshot.InitialVelocity);
        var isActive = item != "none";

        return new ProjectileRenderState(
            snapshot.EntityId,
            snapshot.Kind,
            item,
            DynamicWorldRenderState.SanitizeVector(snapshot.Position),
            velocity,
            ResolveOrientation(velocity),
            DynamicWorldRenderState.SanitizeAge(snapshot.AgeSeconds),
            snapshot.DetonationServerTick,
            snapshot.DetonationGameTimeSeconds is { } time
                ? DynamicWorldRenderState.SanitizeTiming(time)
                : null,
            isActive);
    }

    private static Vector3? ResolveOrientation(Vector3 velocity)
    {
        var horizontalSpeed = MathF.Sqrt((velocity.X * velocity.X) + (velocity.Y * velocity.Y));
        if (horizontalSpeed <= float.Epsilon && MathF.Abs(velocity.Z) <= float.Epsilon)
        {
            return null;
        }

        var pitch = MathF.Atan2(-velocity.Z, horizontalSpeed) * (180f / MathF.PI);
        var yaw = MathF.Atan2(velocity.Y, velocity.X) * (180f / MathF.PI);
        return new Vector3(pitch, yaw, 0f);
    }
}

/// <summary>Normalized rendering contract for a dropped weapon.</summary>
public sealed record DroppedWeaponRenderState
{
    private DroppedWeaponRenderState(
        uint entityId,
        ushort itemDefinitionIndex,
        string modelItem,
        Vector3 position,
        float ageSeconds,
        uint? dropServerTick,
        float? dropGameTimeSeconds,
        bool isActive)
    {
        EntityId = entityId;
        ItemDefinitionIndex = itemDefinitionIndex;
        ModelItem = modelItem;
        Position = position;
        AgeSeconds = ageSeconds;
        DropServerTick = dropServerTick;
        DropGameTimeSeconds = dropGameTimeSeconds;
        IsActive = isActive;
        Alpha = isActive ? 1f : 0f;
    }

    public uint EntityId { get; }
    public ushort ItemDefinitionIndex { get; }
    public string ModelItem { get; }
    public Vector3 Position { get; }
    public float AgeSeconds { get; }
    public uint? DropServerTick { get; }
    public float? DropGameTimeSeconds { get; }
    public bool IsActive { get; }
    public float Alpha { get; }

    internal static DroppedWeaponRenderState FromSnapshot(DroppedWeaponState snapshot)
    {
        var item = DynamicWorldRenderState.ResolveItemDefinition(snapshot.ItemDefinitionIndex);
        return new DroppedWeaponRenderState(
            snapshot.EntityId,
            snapshot.ItemDefinitionIndex,
            item,
            DynamicWorldRenderState.SanitizeVector(snapshot.Position),
            DynamicWorldRenderState.SanitizeAge(snapshot.AgeSeconds),
            snapshot.DropServerTick,
            snapshot.DropGameTimeSeconds is { } time ? DynamicWorldRenderState.SanitizeTiming(time) : null,
            item != "none");
    }
}

/// <summary>Normalized rendering contract for a planted C4 entity and its countdown.</summary>
public sealed record PlantedC4RenderState
{
    private PlantedC4RenderState(
        uint entityId,
        Vector3 position,
        bool isTicking,
        bool hasExploded,
        bool isDefused,
        int bombSite,
        float blowGameTimeSeconds,
        float secondsUntilBlow,
        float ageSeconds)
    {
        EntityId = entityId;
        ModelItem = "weapon_c4";
        Position = position;
        IsTicking = isTicking;
        HasExploded = hasExploded;
        IsDefused = isDefused;
        BombSite = bombSite;
        BlowGameTimeSeconds = blowGameTimeSeconds;
        SecondsUntilBlow = secondsUntilBlow;
        AgeSeconds = ageSeconds;
        IsActive = isTicking && !hasExploded && !isDefused;
        Alpha = IsActive ? 1f : 0f;
    }

    public uint EntityId { get; }
    public string ModelItem { get; }
    public Vector3 Position { get; }
    public bool IsTicking { get; }
    public bool HasExploded { get; }
    public bool IsDefused { get; }
    public int BombSite { get; }
    public float BlowGameTimeSeconds { get; }
    public float SecondsUntilBlow { get; }
    public float AgeSeconds { get; }
    public bool IsActive { get; }
    public float Alpha { get; }

    internal static PlantedC4RenderState FromSnapshot(PlantedC4State snapshot) => new(
        snapshot.EntityId,
        DynamicWorldRenderState.SanitizeVector(snapshot.Position),
        snapshot.IsTicking,
        snapshot.HasExploded,
        snapshot.IsDefused,
        snapshot.BombSite,
        DynamicWorldRenderState.SanitizeTiming(snapshot.BlowGameTimeSeconds),
        DynamicWorldRenderState.SanitizeTiming(snapshot.SecondsUntilBlow),
        DynamicWorldRenderState.SanitizeAge(snapshot.AgeSeconds));
}
