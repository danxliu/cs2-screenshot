using System.Numerics;
using Cs2Shot.Core.Models;
using DemoFile;
using DemoFile.Game.Cs;

namespace Cs2Shot.Demo;

/// <summary>
/// Captures detached player state and keeps only short-lived event history required for
/// actions which are not represented by the current networked entity values.
/// Construct before reading so event history is observed from the start of the demo.
/// </summary>
internal sealed class PlayerStateExtractor
{
    private readonly CsDemoParser _demo;
    private readonly object _historyLock = new();
    private readonly Dictionary<uint, PlayerHistory> _history = [];

    internal PlayerStateExtractor(CsDemoParser demo)
    {
        _demo = demo ?? throw new ArgumentNullException(nameof(demo));

        var events = demo.Source1GameEvents;
        events.RoundStart += _ => ClearHistory();
        events.RoundEnd += _ => ClearHistory();
        events.PlayerDeath += OnPlayerDeath;
        events.PlayerSpawned += OnPlayerSpawned;
        events.PlayerBlind += OnPlayerBlind;
        events.WeaponFire += OnWeaponFire;
        events.WeaponReload += OnWeaponReload;
        events.ItemEquip += OnItemEquip;
        events.GrenadeThrown += OnGrenadeThrown;
    }

    /// <summary>Capture the controller's current pawn, including the focal player.</summary>
    public PlayerSnapshot Capture(CCSPlayerController controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        var pawn = controller.PlayerPawn;
        if (pawn is null || !pawn.IsAlive)
        {
            throw new InvalidOperationException($"Player '{controller.PlayerName}' has no live pawn at tick {_demo.CurrentDemoTick.Value}.");
        }

        var tick = _demo.CurrentDemoTick.Value;
        var activeWeapon = pawn.ActiveWeapon;
        var activeDefinition = activeWeapon?.EconItem.ItemDefinitionIndex;
        var activeWeaponName = activeWeapon is null
            ? "none"
            : MapWeapon(activeWeapon.ServerClass.Name, activeDefinition);
        var weapons = pawn.Weapons
            .Select(weapon => new PlayerWeaponSnapshot
            {
                ServerClassName = weapon.ServerClass.Name,
                Item = MapWeapon(weapon.ServerClass.Name, weapon.EconItem.ItemDefinitionIndex),
                DefinitionIndex = weapon.EconItem.ItemDefinitionIndex,
                AmmoInClip = weapon.Clip1,
                AmmoReserve = weapon.ReserveAmmo.FirstOrDefault(),
                IsActive = activeWeapon is not null && weapon.EntityIndex.Value == activeWeapon.EntityIndex.Value,
                IsReloading = weapon.InReload,
                IsSilenced = weapon.SilencerOn,
                ZoomLevel = weapon is CCSWeaponBaseGun gun ? gun.ZoomLevel : 0
            })
            .ToArray();

        var controllerEntityId = controller.EntityIndex.Value;
        var controllerEntityIdInt = checked((int)controllerEntityId);
        PlayerHistory? history;
        lock (_historyLock)
        {
            _history.TryGetValue(controllerEntityId, out history);
        }

        var elapsed = history?.BlindTick is int blindTick && tick >= blindTick
            ? (tick - blindTick) / (float)CsDemoParser.TickRate
            : 0.0f;
        var duration = history?.BlindDurationSeconds ?? 0.0f;
        var maxAlpha = NormalizeAlpha(pawn.FlashMaxAlpha);
        var flashAlpha = duration > 0.0f
            ? Math.Clamp(maxAlpha * (1.0f - elapsed / duration), 0.0f, 1.0f)
            : 0.0f;
        var aimPunchServices = pawn.AimPunchServices;
        var aimPunch = aimPunchServices is null
            ? Vector3.Zero
            : ToVector3(aimPunchServices.PredictableBaseAngle) + ToVector3(aimPunchServices.UnpredictableBaseAngle);
        var eyeAngles = pawn.EyeAngles;
        var activeGun = activeWeapon as CCSWeaponBaseGun;

        return new PlayerSnapshot
        {
            Name = controller.PlayerName,
            SteamId = controller.SteamID,
            Slot = Math.Max(0, controllerEntityIdInt - 1),
            Team = (CSTeamNumber)controller.TeamNum == CSTeamNumber.CounterTerrorist ? TeamSide.Ct : TeamSide.T,
            Position = ToVector3(pawn.Origin),
            Pitch = eyeAngles.Pitch,
            Yaw = eyeAngles.Yaw,
            DuckAmount = pawn.MovementServices?.DuckAmount ?? 0.0f,
            ActiveWeapon = activeWeaponName,
            FlashAlpha = flashAlpha,
            Tick = tick,
            ControllerEntityId = controllerEntityIdInt,
            PawnEntityId = checked((int)pawn.EntityIndex.Value),
            AgentModel = string.IsNullOrWhiteSpace(controller.PawnCharacterName) ? null : controller.PawnCharacterName,
            AgentDefinitionIndex = controller.PawnCharacterDefIndex,
            Velocity = new Vector3(pawn.Velocity.X, pawn.Velocity.Y, pawn.Velocity.Z),
            IsGrounded = pawn.GroundEntity is not null,
            BodyOrientation = ToVector3(pawn.Rotation),
            AimPunch = aimPunch,
            Health = pawn.Health,
            Armor = pawn.ArmorValue,
            HasHelmet = pawn.ItemServices?.HasHelmet ?? controller.PawnHasHelmet,
            HasDefuser = pawn.ItemServices?.HasDefuser ?? controller.PawnHasDefuser,
            IsScoped = pawn.IsScoped,
            ZoomLevel = activeGun?.ZoomLevel ?? 0,
            AmmoInClip = activeWeapon?.Clip1,
            AmmoReserve = activeWeapon?.ReserveAmmo.FirstOrDefault(),
            Weapons = Array.AsReadOnly(weapons),
            LastFireTick = history?.LastFireTick,
            LastReloadTick = history?.LastReloadTick,
            LastWeaponSwitchTick = history?.LastWeaponSwitchTick,
            LastThrowTick = history?.LastThrowTick,
            IsReloading = activeWeapon?.InReload ?? false,
            FlashDurationSeconds = duration,
            FlashElapsedSeconds = Math.Min(elapsed, duration)
        };
    }

    /// <summary>
    /// Resolve a CS item definition index to the normalized item name used by this project.
    /// Unknown indices fall back to recognizable server-class names, then "none".
    /// </summary>
    public static string MapWeapon(string serverClassName, ushort? defIndex)
    {
        if (defIndex is ushort index && ItemNames.TryGetValue(index, out var item))
        {
            return item;
        }

        if (!string.IsNullOrWhiteSpace(serverClassName))
        {
            var name = serverClassName.Trim();
            if (name.StartsWith("weapon_", StringComparison.OrdinalIgnoreCase))
            {
                return NormalizeKnife(name);
            }

            var classMap = new (string Marker, string Item)[]
            {
                ("AK47", "weapon_ak47"), ("AUG", "weapon_aug"), ("AWP", "weapon_awp"),
                ("Bizon", "weapon_bizon"), ("CZ75", "weapon_cz75a"), ("Deagle", "weapon_deagle"),
                ("Elite", "weapon_elite"), ("Famas", "weapon_famas"), ("FiveSeven", "weapon_fiveseven"),
                ("G3SG1", "weapon_g3sg1"), ("Galil", "weapon_galilar"), ("Glock", "weapon_glock"),
                ("HKP2000", "weapon_hkp2000"), ("M249", "weapon_m249"), ("M4A1Silencer", "weapon_m4a1_silencer"),
                ("M4A1", "weapon_m4a1"), ("MAC10", "weapon_mac10"), ("MAG7", "weapon_mag7"),
                ("MP5SD", "weapon_mp5sd"), ("MP7", "weapon_mp7"), ("MP9", "weapon_mp9"),
                ("Negev", "weapon_negev"), ("Nova", "weapon_nova"), ("P250", "weapon_p250"),
                ("P90", "weapon_p90"), ("SCAR20", "weapon_scar20"), ("SG556", "weapon_sg556"),
                ("SSG08", "weapon_ssg08"), ("Sawedoff", "weapon_sawedoff"), ("Tec9", "weapon_tec9"),
                ("Taser", "weapon_taser"), ("UMP45", "weapon_ump45"), ("USP", "weapon_usp_silencer"),
                ("XM1014", "weapon_xm1014"), ("Incendiary", "weapon_incgrenade"),
                ("Molotov", "weapon_molotov"), ("Smoke", "weapon_smokegrenade"),
                ("Flashbang", "weapon_flashbang"), ("HEGrenade", "weapon_hegrenade"),
                ("Decoy", "weapon_decoy"), ("C4", "weapon_c4"), ("Knife", "weapon_knife")
            };

            foreach (var (marker, normalized) in classMap)
            {
                if (name.Contains(marker, StringComparison.OrdinalIgnoreCase))
                {
                    return normalized;
                }
            }
        }

        return "none";
    }

    private void OnPlayerDeath(Source1PlayerDeathEvent ev) => ClearPlayer(ev.Player);

    private void OnPlayerSpawned(Source1PlayerSpawnedEvent ev) => ClearPlayer(ev.Player);

    private void OnPlayerBlind(Source1PlayerBlindEvent ev)
    {
        if (ev.Player is null)
        {
            return;
        }

        var tick = _demo.CurrentDemoTick.Value;
        lock (_historyLock)
        {
            var id = ev.Player.EntityIndex.Value;
            _history.TryGetValue(id, out var previous);
            _history[id] = (previous ?? new PlayerHistory()) with
            {
                BlindTick = tick,
                BlindDurationSeconds = Math.Max(0.0f, ev.BlindDuration)
            };
        }
    }

    private void OnWeaponFire(Source1WeaponFireEvent ev) => UpdatePlayer(ev.Player, h => h with { LastFireTick = _demo.CurrentDemoTick.Value });

    private void OnWeaponReload(Source1WeaponReloadEvent ev) => UpdatePlayer(ev.Player, h => h with { LastReloadTick = _demo.CurrentDemoTick.Value });

    private void OnItemEquip(Source1ItemEquipEvent ev) => UpdatePlayer(ev.Player, h => h with { LastWeaponSwitchTick = _demo.CurrentDemoTick.Value });

    private void OnGrenadeThrown(Source1GrenadeThrownEvent ev) => UpdatePlayer(ev.Player, h => h with { LastThrowTick = _demo.CurrentDemoTick.Value });

    private void UpdatePlayer(CCSPlayerController? player, Func<PlayerHistory, PlayerHistory> update)
    {
        if (player is null)
        {
            return;
        }

        lock (_historyLock)
        {
            var id = player.EntityIndex.Value;
            _history.TryGetValue(id, out var previous);
            _history[id] = update(previous ?? new PlayerHistory());
        }
    }

    private void ClearPlayer(CCSPlayerController? player)
    {
        if (player is null)
        {
            return;
        }

        lock (_historyLock)
        {
            _history.Remove(player.EntityIndex.Value);
        }
    }

    private void ClearHistory()
    {
        lock (_historyLock)
        {
            _history.Clear();
        }
    }

    private static float NormalizeAlpha(float value) => Math.Clamp(value > 1.0f ? value / 255.0f : value, 0.0f, 1.0f);

    private static Vector3 ToVector3(DemoFile.Vector value) => new(value.X, value.Y, value.Z);

    private static Vector3 ToVector3(QAngle value) => new(value.Pitch, value.Yaw, value.Roll);

    private static string NormalizeKnife(string name) => name.Contains("knife", StringComparison.OrdinalIgnoreCase)
        ? "weapon_knife"
        : name.ToLowerInvariant();

    private sealed record PlayerHistory
    {
        public int? LastFireTick { get; init; }
        public int? LastReloadTick { get; init; }
        public int? LastWeaponSwitchTick { get; init; }
        public int? LastThrowTick { get; init; }
        public int? BlindTick { get; init; }
        public float BlindDurationSeconds { get; init; }
    }

    private static readonly IReadOnlyDictionary<ushort, string> ItemNames = new Dictionary<ushort, string>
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
        [500] = "weapon_knife", [503] = "weapon_knife", [505] = "weapon_knife", [506] = "weapon_knife", [507] = "weapon_knife",
        [508] = "weapon_knife", [509] = "weapon_knife", [512] = "weapon_knife", [514] = "weapon_knife",
        [515] = "weapon_knife", [516] = "weapon_knife", [517] = "weapon_knife", [518] = "weapon_knife",
        [519] = "weapon_knife", [520] = "weapon_knife", [521] = "weapon_knife", [522] = "weapon_knife",
        [523] = "weapon_knife", [525] = "weapon_knife", [526] = "weapon_knife"
    };
}
