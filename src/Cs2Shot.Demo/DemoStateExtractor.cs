using System.Numerics;
using Cs2Shot.Core.Models;
using DemoFile;
using DemoFile.Game.Cs;

namespace Cs2Shot.Demo;

/// <summary>Extracts a detached first-person gameplay snapshot from a CS2 demo.</summary>
public sealed class DemoStateExtractor : IDemoStateProvider
{
    public async Task<DemoSummary> InspectAsync(string demoPath, CancellationToken ct = default)
    {
        ValidatePath(demoPath);
        var demo = new CsDemoParser();
        await using var stream = File.OpenRead(demoPath);
        var reader = DemoFileReader.Create(demo, stream);
        await reader.StartReadingAsync(ct);

        var players = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lastTick = 0;
        while (await reader.MoveNextAsync(ct))
        {
            foreach (var player in demo.Players)
            {
                if (!string.IsNullOrWhiteSpace(player.PlayerName)) players.Add(player.PlayerName);
            }
            lastTick = Math.Max(lastTick, demo.CurrentDemoTick.Value);
        }

        return new DemoSummary
        {
            MapName = demo.ServerInfo?.MapName ?? "unknown",
            TickRate = CsDemoParser.TickRate,
            TotalTicks = demo.TickCount.Value > 0 ? demo.TickCount.Value : lastTick,
            Players = players.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray()
        };
    }

    public async Task<RenderStateSnapshot> ExtractSnapshotAsync(DemoSelector selector, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ValidatePath(selector.Path);

        var demo = new CsDemoParser();
        var playerExtractor = new PlayerStateExtractor(demo);
        var utilityExtractor = new UtilityStateExtractor(demo);
        await using var stream = File.OpenRead(selector.Path);
        var reader = DemoFileReader.Create(demo, stream);
        await reader.StartReadingAsync(ct);

        var timeline = new DemoTimeline(demo);
        await timeline.ReadToAsync(reader, selector, ct);

        var focalController = SelectPlayer(demo, selector.Player, timeline.RequestedTick ?? demo.CurrentDemoTick.Value);
        var focal = playerExtractor.Capture(focalController);
        var pawn = focalController.PlayerPawn!;
        var cameraPosition = ToVec3(pawn.Origin) + new Vector3(0, 0, pawn.ViewOffset.Z);
        var hasViewmodel = pawn.ViewmodelFOV is >= 54 and <= 68;
        var viewmodel = new ViewmodelSpec
        {
            Item = focal.ActiveWeapon,
            Team = focal.Team,
            Fov = hasViewmodel ? pawn.ViewmodelFOV : 60,
            OffsetX = hasViewmodel ? pawn.ViewmodelOffsetX : 1,
            OffsetY = hasViewmodel ? pawn.ViewmodelOffsetY : 1,
            OffsetZ = hasViewmodel ? pawn.ViewmodelOffsetZ : -1,
            LeftHand = pawn.LeftHanded,
            ZoomLevel = focal.ZoomLevel
        };

        var otherPlayers = demo.Players
            .Where(player => player != focalController && player.PlayerPawn is { IsAlive: true })
            .Select(player => playerExtractor.Capture(player))
            .ToArray();

        return new RenderStateSnapshot
        {
            MapName = demo.ServerInfo?.MapName ?? throw new InvalidOperationException("Demo header did not contain a map name."),
            RequestedTick = timeline.RequestedTick,
            Tick = demo.CurrentDemoTick.Value,
            ServerTick = checked((int)demo.CurrentGameTick.Value),
            TickRate = CsDemoParser.TickRate,
            RoundNumber = timeline.RoundNumber,
            RoundTimeSeconds = timeline.RoundTimeSeconds,
            Phase = timeline.Phase,
            Camera = new CameraSpec
            {
                Position = cameraPosition,
                Origin = PositionOrigin.Eye,
                Stance = focal.DuckAmount > 0.5f ? PlayerStance.Crouching : PlayerStance.Standing,
                DuckAmount = focal.DuckAmount,
                Pitch = focal.Pitch,
                Yaw = focal.Yaw
            },
            Viewmodel = viewmodel,
            PlayerName = focal.Name,
            Health = focal.Health,
            Armor = focal.Armor,
            HasHelmet = focal.HasHelmet,
            AmmoInClip = focal.AmmoInClip,
            AmmoReserve = focal.AmmoReserve,
            FlashAlpha = focal.FlashAlpha,
            FocalPlayer = focal,
            OtherPlayers = otherPlayers,
            Utility = utilityExtractor.Capture()
        };
    }

    private static CCSPlayerController SelectPlayer(CsDemoParser demo, string? selector, int tick)
    {
        var choices = demo.PlayersIncludingDisconnected
            .Select(player => new PlayerChoice(
                Math.Max(0, checked((int)player.EntityIndex.Value - 1)),
                player.SteamID,
                player.PlayerName,
                player.PlayerPawn is { IsAlive: true }))
            .ToArray();
        var slot = PlayerSelection.ResolveSlot(choices, selector, tick);
        return demo.PlayersIncludingDisconnected.First(player => player.EntityIndex.Value == slot + 1);
    }

    private static void ValidatePath(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"Demo file not found: '{path}'.", path);
    }

    private static Vector3 ToVec3(DemoFile.Vector value) => new(value.X, value.Y, value.Z);
}
