using System.Numerics;
using Cs2Shot.Core.Models;

namespace Cs2Shot.Core.Models;

/// <summary>
/// Normalized world/player state snapshot produced either from direct CLI parameters
/// or from a demo parser (IDemoStateProvider). Keeps extra players & utility ready for v1.1.
/// </summary>
public sealed record RenderStateSnapshot
{
    public required string MapName { get; init; }
    public int? Tick { get; init; }
    public float? TickRate { get; init; }
    public int? RoundNumber { get; init; }
    public float? RoundTimeSeconds { get; init; }

    public required CameraSpec Camera { get; init; }
    public required ViewmodelSpec Viewmodel { get; init; }

    public string? PlayerName { get; init; }
    public int? Health { get; init; }
    public int? Armor { get; init; }
    public bool? HasHelmet { get; init; }
    public int? AmmoInClip { get; init; }
    public int? AmmoReserve { get; init; }
    public float FlashAlpha { get; init; }

    // Reserved for v1.1 scene-node injection:
    public IReadOnlyList<WorldPlayerState> OtherPlayers { get; init; } = [];
    public IReadOnlyList<ActiveUtilityState> ActiveUtility { get; init; } = [];
}

public sealed record WorldPlayerState
{
    public required string Name { get; init; }
    public TeamSide Team { get; init; }
    public Vector3 Position { get; init; }
    public float Pitch { get; init; }
    public float Yaw { get; init; }
    public float DuckAmount { get; init; }
    public string? ActiveWeapon { get; init; }
}

public enum UtilityKind
{
    Smoke,
    Molotov,
    Incendiary,
    Flashbang,
    HeGrenade,
    Decoy,
    PlantedC4
}

public sealed record ActiveUtilityState
{
    public UtilityKind Kind { get; init; }
    public Vector3 Position { get; init; }
    public bool Detonated { get; init; }
    public float AgeSeconds { get; init; }
}
