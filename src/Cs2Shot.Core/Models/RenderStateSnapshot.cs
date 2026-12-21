using System.Numerics;

namespace Cs2Shot.Core.Models;

/// <summary>
/// Normalized world/player state snapshot produced either from direct CLI parameters
/// or from a demo parser (IDemoStateProvider).
/// </summary>
public sealed record RenderStateSnapshot
{
    public required string MapName { get; init; }
    public int? RequestedTick { get; init; }
    public int? Tick { get; init; }
    public int? ServerTick { get; init; }
    public float? TickRate { get; init; }
    public double? TimeSeconds => TickRate > 0 ? Tick / (double?)TickRate : null;
    public string? Phase { get; init; }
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

    public PlayerSnapshot? FocalPlayer { get; init; }
    public IReadOnlyList<PlayerSnapshot> OtherPlayers { get; init; } = [];
    public UtilitySnapshot? Utility { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ActiveUtilityState> ActiveUtility => Utility?.ActiveUtility ?? [];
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
