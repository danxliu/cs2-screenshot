using System.Numerics;

namespace Cs2Shot.Core.Models;

/// <summary>A detached, immutable-value view of one player's state at a demo tick.</summary>
public sealed record PlayerSnapshot
{
    public required string Name { get; init; }
    public ulong SteamId { get; init; }
    /// <summary>Zero-based player slot.</summary>
    public int Slot { get; init; }
    public TeamSide Team { get; init; }
    public Vector3 Position { get; init; }
    public float Pitch { get; init; }
    public float Yaw { get; init; }
    public float DuckAmount { get; init; }
    /// <summary>Normalized CS item name, such as "weapon_ak47"; "none" if unavailable.</summary>
    public string ActiveWeapon { get; init; } = "none";
    /// <summary>Flash overlay alpha normalized to [0, 1].</summary>
    public float FlashAlpha { get; init; }

    public int Tick { get; init; }
    public int ControllerEntityId { get; init; }
    public int? PawnEntityId { get; init; }
    public string? AgentModel { get; init; }
    public ushort AgentDefinitionIndex { get; init; }
    public Vector3 Velocity { get; init; }
    public bool IsGrounded { get; init; }
    public Vector3 BodyOrientation { get; init; }
    public Vector3 AimPunch { get; init; }
    public int Health { get; init; }
    public int Armor { get; init; }
    public bool HasHelmet { get; init; }
    public bool HasDefuser { get; init; }
    public bool IsScoped { get; init; }
    public int ZoomLevel { get; init; }
    public int? AmmoInClip { get; init; }
    public int? AmmoReserve { get; init; }
    public IReadOnlyList<PlayerWeaponSnapshot> Weapons { get; init; } = Array.Empty<PlayerWeaponSnapshot>();

    /// <summary>Absolute demo ticks for the latest observed action, if its event was present.</summary>
    public int? LastFireTick { get; init; }
    public int? LastReloadTick { get; init; }
    public int? LastWeaponSwitchTick { get; init; }
    public int? LastThrowTick { get; init; }
    public bool IsReloading { get; init; }

    /// <summary>Total duration reported by player_blind, in seconds.</summary>
    public float FlashDurationSeconds { get; init; }
    /// <summary>Elapsed time since the latest player_blind event, in seconds.</summary>
    public float FlashElapsedSeconds { get; init; }
}

/// <summary>A copied weapon/equipment entry from the player's current inventory.</summary>
public sealed record PlayerWeaponSnapshot
{
    public required string ServerClassName { get; init; }
    public string Item { get; init; } = "none";
    public ushort? DefinitionIndex { get; init; }
    public int? AmmoInClip { get; init; }
    public int? AmmoReserve { get; init; }
    public bool IsActive { get; init; }
    public bool IsReloading { get; init; }
    public bool IsSilenced { get; init; }
    public int ZoomLevel { get; init; }
}
