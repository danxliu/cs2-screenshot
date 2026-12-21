using System.Numerics;

namespace Cs2Shot.Core.Models;

/// <summary>
/// Immutable, parser-independent utility and world-object state at a demo position.
/// DemoTick is the recording tick; ServerTick and all event/effect ticks are server ticks.
/// </summary>
public sealed record UtilitySnapshot
{
    public int DemoTick { get; init; }
    public uint ServerTick { get; init; }
    public float GameTimeSeconds { get; init; }

    // Kept in the same shape as RenderStateSnapshot.ActiveUtility for compatibility.
    public IReadOnlyList<ActiveUtilityState> ActiveUtility { get; init; } = Array.Empty<ActiveUtilityState>();

    public IReadOnlyList<UtilityProjectileState> InFlightProjectiles { get; init; } = Array.Empty<UtilityProjectileState>();
    public IReadOnlyList<SmokeState> Smokes { get; init; } = Array.Empty<SmokeState>();
    public IReadOnlyList<InfernoState> Infernos { get; init; } = Array.Empty<InfernoState>();
    public IReadOnlyList<InfernoPatchState> BurningPatches { get; init; } = Array.Empty<InfernoPatchState>();
    public IReadOnlyList<DroppedWeaponState> DroppedWeapons { get; init; } = Array.Empty<DroppedWeaponState>();
    public IReadOnlyList<PlantedC4State> PlantedC4 { get; init; } = Array.Empty<PlantedC4State>();
    public IReadOnlyList<UtilityDetonationState> RecentDetonations { get; init; } = Array.Empty<UtilityDetonationState>();
}

/// <summary>A grenade projectile that has been thrown and has not yet detonated.</summary>
public sealed record UtilityProjectileState
{
    public uint EntityId { get; init; }
    public required string ServerClass { get; init; }
    public UtilityKind Kind { get; init; }
    public Vector3 Position { get; init; }
    public Vector3 InitialPosition { get; init; }
    public Vector3 InitialVelocity { get; init; }
    public uint? DetonationServerTick { get; init; }
    public float? DetonationGameTimeSeconds { get; init; }
    public float AgeSeconds { get; init; }
}

/// <summary>Smoke grenade effect state. VoxelData is a defensive, read-only copy.</summary>
public sealed record SmokeState
{
    public uint EntityId { get; init; }
    public required string ServerClass { get; init; }
    public Vector3 Position { get; init; }
    public Vector3 DetonationPosition { get; init; }
    public bool HasDetonated { get; init; }
    public uint? EffectServerTick { get; init; }
    public int VoxelUpdate { get; init; }
    public IReadOnlyList<byte> VoxelData { get; init; } = Array.Empty<byte>();
    public float AgeSeconds { get; init; }
}

/// <summary>An inferno entity and its timing, with patch coordinates listed separately.</summary>
public sealed record InfernoState
{
    public uint EntityId { get; init; }
    public Vector3 Position { get; init; }
    public UtilityKind Kind { get; init; }
    public uint? EffectServerTick { get; init; }
    public float LifetimeSeconds { get; init; }
    public float AgeSeconds { get; init; }
    public IReadOnlyList<InfernoPatchState> BurningPatches { get; init; } = Array.Empty<InfernoPatchState>();
}

/// <summary>A single currently-burning inferno patch at its actual networked world position.</summary>
public sealed record InfernoPatchState
{
    public uint InfernoEntityId { get; init; }
    public int PatchIndex { get; init; }
    public Vector3 Position { get; init; }
    public Vector3 BurnNormal { get; init; }
}

/// <summary>A weapon entity with no owning entity; item definition and server class remain raw.</summary>
public sealed record DroppedWeaponState
{
    public uint EntityId { get; init; }
    public required string ServerClass { get; init; }
    public ushort ItemDefinitionIndex { get; init; }
    public Vector3 Position { get; init; }
    public uint? DropServerTick { get; init; }
    public float? DropGameTimeSeconds { get; init; }
    public float AgeSeconds { get; init; }
}

/// <summary>A planted bomb entity with server-game-time countdown information.</summary>
public sealed record PlantedC4State
{
    public uint EntityId { get; init; }
    public Vector3 Position { get; init; }
    public bool IsTicking { get; init; }
    public bool HasExploded { get; init; }
    public bool IsDefused { get; init; }
    public int BombSite { get; init; }
    public float BlowGameTimeSeconds { get; init; }
    public float SecondsUntilBlow { get; init; }
    public float AgeSeconds { get; init; }
}

/// <summary>A transient server event retained as scalar data, independent of parser entities.</summary>
public sealed record UtilityDetonationState
{
    public UtilityKind Kind { get; init; }
    public int EntityId { get; init; }
    public Vector3 Position { get; init; }
    public int DemoTick { get; init; }
    public uint ServerTick { get; init; }
    public float GameTimeSeconds { get; init; }
    public float AgeSeconds { get; init; }
}
