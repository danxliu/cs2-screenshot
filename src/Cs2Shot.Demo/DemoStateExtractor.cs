using System.Numerics;
using Cs2Shot.Core.Models;
using DemoFile;
using DemoFile.Game.Cs;

namespace Cs2Shot.Demo;

/// <summary>
/// Extracts CS2 world/player state snapshots from .dem files using DemoFile.Game.Cs.
/// Populates focal player POV, health/armor/ammo/flash, plus OtherPlayers & ActiveUtility
/// so v1.1 scene-node injection requires zero parser changes.
/// </summary>
public sealed class DemoStateExtractor : IDemoStateProvider
{
    public async Task<DemoSummary> InspectAsync(string demoPath, CancellationToken ct = default)
    {
        if (!File.Exists(demoPath))
        {
            throw new FileNotFoundException($"Demo file not found: '{demoPath}'.", demoPath);
        }

        var demo = new CsDemoParser();
        var players = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        await using var stream = File.OpenRead(demoPath);
        var reader = DemoFileReader.Create(demo, stream);
        await reader.StartReadingAsync(ct);

        // A missing playback count requires scanning to EOF. Otherwise only sample the roster.
        var totalTicks = demo.TickCount.Value;
        var lastTick = 0;
        while (await reader.MoveNextAsync(ct))
        {
            foreach (var p in demo.Players)
            {
                if (!string.IsNullOrWhiteSpace(p.PlayerName))
                {
                    players.Add(p.PlayerName);
                }
            }

            lastTick = Math.Max(lastTick, demo.CurrentDemoTick.Value);
            if (totalTicks > 0 && lastTick >= 1024 && players.Count > 0)
            {
                break;
            }
        }

        var mapName = demo.ServerInfo?.MapName ?? "unknown";
        return new DemoSummary
        {
            MapName = mapName,
            TickRate = CsDemoParser.TickRate,
            TotalTicks = totalTicks > 0 ? totalTicks : lastTick,
            Players = players.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    public async Task<RenderStateSnapshot> ExtractSnapshotAsync(DemoSelector selector, CancellationToken ct = default)
    {
        if (!File.Exists(selector.Path))
        {
            throw new FileNotFoundException($"Demo file not found: '{selector.Path}'.", selector.Path);
        }

        var demo = new CsDemoParser();
        await using var stream = File.OpenRead(selector.Path);
        var reader = DemoFileReader.Create(demo, stream);
        await reader.StartReadingAsync(ct);

        int targetTick;
        if (selector.Tick.HasValue)
        {
            targetTick = selector.Tick.Value;
        }
        else if (selector.Round.HasValue)
        {
            targetTick = await FindRoundTickAsync(demo, reader, selector.Round.Value, selector.RoundTimeSeconds ?? 15.0f, ct);
        }
        else
        {
            targetTick = demo.TickCount.Value > 0 ? Math.Min(1000, demo.TickCount.Value - 1) : 1000;
        }

        if (selector.Tick is null && selector.Round is null)
        {
            // Short or incomplete recordings may have no seekable full packet.
            while (await reader.MoveNextAsync(ct) && demo.CurrentDemoTick.Value < targetTick) { }
            targetTick = demo.CurrentDemoTick.Value;
        }
        else
        {
            await reader.SeekToTickAsync(new DemoTick(targetTick), ct);
        }

        var mapName = demo.ServerInfo?.MapName
                      ?? throw new InvalidOperationException("Demo header did not contain a map name.");

        var focalController = SelectPlayer(demo, selector.Player);
        var focalPawn = focalController?.PlayerPawn;

        if (focalController is null || focalPawn is null)
        {
            var available = string.Join(", ", demo.Players.Select(p => p.PlayerName));
            throw new InvalidOperationException(
                $"Could not resolve player '{selector.Player ?? "(first alive)"}' at tick {targetTick}. Available: {available}");
        }

        var origin = ToVec3(focalPawn.Origin);
        var viewOffset = new Vector3(0, 0, focalPawn.ViewOffset.Z);
        var eyePos = origin + viewOffset;
        var eyeAngles = focalPawn.EyeAngles;

        var activeWeapon = focalPawn.ActiveWeapon;
        var weaponClass = activeWeapon?.ServerClass.Name ?? "none";
        var itemName = MapServerWeaponName(weaponClass, activeWeapon?.EconItem.ItemDefinitionIndex);

        var team = (CSTeamNumber)focalController.TeamNum == CSTeamNumber.CounterTerrorist ? TeamSide.Ct : TeamSide.T;
        var duckAmount = focalPawn.MovementServices?.DuckAmount ?? 0.0f;

        var otherPlayers = new List<WorldPlayerState>();
        foreach (var ctrl in demo.Players)
        {
            if (ctrl == focalController || ctrl.PlayerPawn is not { IsAlive: true } pawn)
            {
                continue;
            }

            otherPlayers.Add(new WorldPlayerState
            {
                Name = ctrl.PlayerName,
                Team = (CSTeamNumber)ctrl.TeamNum == CSTeamNumber.CounterTerrorist ? TeamSide.Ct : TeamSide.T,
                Position = ToVec3(pawn.Origin),
                Pitch = pawn.EyeAngles.Pitch,
                Yaw = pawn.EyeAngles.Yaw,
                DuckAmount = pawn.MovementServices?.DuckAmount ?? 0.0f,
                ActiveWeapon = pawn.ActiveWeapon?.ServerClass.Name
            });
        }

        var zoomLevel = activeWeapon is CCSWeaponBaseGun gun ? (int)gun.ZoomLevel : 0;
        var ammoClip = activeWeapon?.Clip1;
        var ammoReserve = activeWeapon?.ReserveAmmo.FirstOrDefault();

        // Approximate flash alpha from remaining flash duration
        var flashAlpha = focalPawn.FlashDuration > 0.0f
            ? Math.Clamp(focalPawn.FlashDuration / 3.0f, 0.0f, 1.0f)
            : 0.0f;

        var rules = demo.Entities.OfType<CCSGameRulesProxy>().FirstOrDefault()?.GameRules;
        var hasViewmodel = focalPawn.ViewmodelFOV is >= 54 and <= 68;
        return new RenderStateSnapshot
        {
            MapName = mapName,
            Tick = demo.CurrentDemoTick.Value,
            TickRate = CsDemoParser.TickRate,
            RoundNumber = rules?.TotalRoundsPlayed + 1,
            Camera = new CameraSpec
            {
                Position = eyePos,
                Origin = PositionOrigin.Eye,
                Stance = duckAmount > 0.5f ? PlayerStance.Crouching : PlayerStance.Standing,
                DuckAmount = duckAmount,
                Pitch = eyeAngles.Pitch,
                Yaw = eyeAngles.Yaw,
                Roll = eyeAngles.Roll
            },
            Viewmodel = new ViewmodelSpec
            {
                Item = itemName,
                Team = team,
                Fov = hasViewmodel ? focalPawn.ViewmodelFOV : 60,
                OffsetX = hasViewmodel ? focalPawn.ViewmodelOffsetX : 1,
                OffsetY = hasViewmodel ? focalPawn.ViewmodelOffsetY : 1,
                OffsetZ = hasViewmodel ? focalPawn.ViewmodelOffsetZ : -1,
                LeftHand = focalPawn.LeftHanded,
                ZoomLevel = zoomLevel
            },
            PlayerName = focalController.PlayerName,
            Health = focalPawn.Health,
            Armor = focalPawn.ArmorValue,
            HasHelmet = focalPawn.ItemServices?.HasHelmet,
            AmmoInClip = ammoClip,
            AmmoReserve = ammoReserve,
            FlashAlpha = flashAlpha,
            OtherPlayers = otherPlayers
        };
    }

    private static async Task<int> FindRoundTickAsync(
        CsDemoParser demo,
        DemoFileReader<CsDemoParser> reader,
        int targetRound,
        float roundTimeSeconds,
        CancellationToken ct)
    {
        var currentRound = 0;
        int? roundFreezeEndTick = null;

        demo.Source1GameEvents.RoundStart += _ =>
        {
            currentRound++;
            roundFreezeEndTick = null;
        };

        demo.Source1GameEvents.RoundFreezeEnd += _ =>
        {
            if (currentRound == targetRound)
            {
                roundFreezeEndTick = demo.CurrentDemoTick.Value;
            }
        };

        while (await reader.MoveNextAsync(ct))
        {
            if (roundFreezeEndTick.HasValue)
            {
                var offsetTicks = (int)MathF.Round(roundTimeSeconds * CsDemoParser.TickRate);
                return roundFreezeEndTick.Value + offsetTicks;
            }
        }

        throw new InvalidOperationException($"Round {targetRound} was not found in demo.");
    }

    private static CCSPlayerController? SelectPlayer(CsDemoParser demo, string? selector)
    {
        if (string.IsNullOrWhiteSpace(selector))
        {
            return demo.Players.FirstOrDefault(p => p.PlayerPawn is { IsAlive: true });
        }

        // Match exact name, partial name, SteamID64, or player slot
        var byName = demo.Players.FirstOrDefault(p =>
            p.PlayerName.Equals(selector, StringComparison.OrdinalIgnoreCase));
        if (byName is not null) return byName;

        if (uint.TryParse(selector, out var slot) && slot < demo.MaxPlayers)
        {
            return demo.Players.FirstOrDefault(p => p.EntityIndex.Value == slot + 1);
        }

        if (ulong.TryParse(selector, out var steamId))
        {
            return demo.Players.FirstOrDefault(p => p.SteamID == steamId);
        }

        return demo.Players.FirstOrDefault(p =>
            p.PlayerName.Contains(selector, StringComparison.OrdinalIgnoreCase));
    }

    private static Vector3 ToVec3(DemoFile.Vector v) => new(v.X, v.Y, v.Z);

    private static string MapServerWeaponName(string serverClassName, ushort? defIndex) => defIndex switch
    {
        1 => "weapon_deagle",
        3 => "weapon_fiveseven",
        4 => "weapon_glock",
        7 => "weapon_ak47",
        9 => "weapon_awp",
        10 => "weapon_famas",
        13 => "weapon_galilar",
        16 => "weapon_m4a1",
        17 => "weapon_mac10",
        30 => "weapon_tec9",
        34 => "weapon_mp9",
        36 => "weapon_p250",
        40 => "weapon_ssg08",
        43 => "weapon_flashbang",
        44 => "weapon_hegrenade",
        45 => "weapon_smokegrenade",
        46 => "weapon_molotov",
        47 => "weapon_decoy",
        48 => "weapon_incgrenade",
        49 => "weapon_c4",
        60 => "weapon_m4a1_silencer",
        61 => "weapon_usp_silencer",
        _ when serverClassName.Contains("Knife", StringComparison.OrdinalIgnoreCase) => "weapon_knife",
        _ => "none"
    };
}
