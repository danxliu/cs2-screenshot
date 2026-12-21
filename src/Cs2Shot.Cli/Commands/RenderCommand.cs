using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Cs2Shot.Core.Assets;
using Cs2Shot.Core.Crosshair;
using Cs2Shot.Core.Math;
using Cs2Shot.Core.Models;
using Cs2Shot.Demo;
using Cs2Shot.Overlay;
using Cs2Shot.Renderer.Scene;
using SkiaSharp;
using Spectre.Console.Cli;

namespace Cs2Shot.Cli.Commands;

public sealed class RenderSettings : DemoSelectionSettings
{
    [CommandOption("-m|--map <MAP>")]
    [Description("Map name (e.g. de_mirage) or path to a .vpk file.")]
    public string? Map { get; init; }

    [CommandOption("--assets <PATH>")]
    [Description("Path to CS2 game/csgo directory or a pruned cs2shot bundle directory.")]
    public string? AssetsPath { get; init; }

    [CommandOption("--pos <XYZ>")]
    [Description("Camera position as 'x y z' (e.g. '-1168 -904 -168').")]
    public string? Pos { get; init; }

    [CommandOption("--origin <ORIGIN>")]
    [Description("Position origin: 'feet' (default) or 'eye'.")]
    public string Origin { get; init; } = "feet";

    [CommandOption("--stance <STANCE>")]
    [Description("Player stance when origin=feet: 'standing' (default) or 'crouching'.")]
    public string Stance { get; init; } = "standing";

    [CommandOption("--ang <PYR>")]
    [Description("Camera angles in degrees as 'pitch yaw [[roll]]'.")]
    public string? Ang { get; init; }

    [CommandOption("--setpos <CMD>")]
    [Description("Pasted CS2 console string, e.g. 'setpos_exact x y z; setang_exact p y r'.")]
    public string? SetPos { get; init; }

    [CommandOption("--fov <DEG>")]
    [Description("Optional vertical FOV override in degrees (default: CS2 90° @ 4:3 ≈ 73.74°).")]
    public float? Fov { get; init; }

    [CommandOption("--item <ITEM>")]
    [Description("Held weapon/grenade/knife (e.g. weapon_ak47, weapon_smokegrenade, none).")]
    public string? Item { get; init; }

    [CommandOption("--team <TEAM>")]
    [Description("Viewmodel team side: 'ct' or 't'.")]
    public string? Team { get; init; }

    [CommandOption("--viewmodel-fov <DEG>")]
    [Description("First-person viewmodel FOV (54..68, default 60).")]
    public float? ViewmodelFov { get; init; }

    [CommandOption("--viewmodel-offset <XYZ>")]
    [Description("Viewmodel offset 'x y z' (default '1 1 -1').")]
    public string? ViewmodelOffset { get; init; }

    [CommandOption("--viewmodel-state <STATE>")]
    [Description("Viewmodel pose/state: idle, draw, inspect, pullpin.")]
    public string? ViewmodelState { get; init; }

    [CommandOption("--left-hand")]
    [Description("Mirror viewmodel to left hand.")]
    public bool LeftHand { get; init; }

    [CommandOption("--right-hand")]
    [Description("Force a right-handed viewmodel even in a left-handed demo.")]
    public bool RightHand { get; init; }

    [CommandOption("--zoom <LEVEL>")]
    [Description("Sniper zoom level: 0 (hipfire), 1 (first scope), 2 (second scope).")]
    public int? Zoom { get; init; }

    [CommandOption("--crosshair <CODE>")]
    [Description("Current CS2 crosshair share code (CS... format).")]
    public string? CrosshairCode { get; init; }

    [CommandOption("--grenade-crosshair <MODE>")]
    [Description("Grenade lineup reticle mode: auto (default), on, off.")]
    public string GrenadeCrosshair { get; init; } = "auto";

    [CommandOption("--keep-user-crosshair <BOOL>")]
    [DefaultValue(false)]
    [Description("Keep base crosshair visible on top of the grenade lineup reticle (default false).")]
    public bool KeepUserCrosshair { get; init; }

    [CommandOption("--grenade-labels <BOOL>")]
    [DefaultValue(true)]
    [Description("Draw -5x..5x / -5y..5y ruler labels on grenade lineup reticle ticks (default true).")]
    public bool GrenadeLabels { get; init; } = true;

    [CommandOption("--show-viewmodel <BOOL>")]
    [DefaultValue(true)]
    public bool ShowViewmodel { get; init; } = true;

    [CommandOption("--show-crosshair <BOOL>")]
    [DefaultValue(true)]
    public bool ShowCrosshair { get; init; } = true;

    [CommandOption("--show-hud <BOOL>")]
    [DefaultValue(false)]
    public bool ShowHud { get; init; }

    [CommandOption("--show-players <BOOL>")]
    [DefaultValue(false)]
    [Description("Reserved for v1.1 (world player models from demos).")]
    public bool ShowPlayers { get; init; }

    [CommandOption("--show-utility <BOOL>")]
    [DefaultValue(false)]
    [Description("Reserved for v1.1 (smoke/molotov/projectile proxies from demos).")]
    public bool ShowUtility { get; init; }

    [CommandOption("--show-flash <BOOL>")]
    [DefaultValue(true)]
    public bool ShowFlash { get; init; } = true;

    [CommandOption("--demo <PATH>")]
    [Description("Path to a CS2 .dem replay file.")]
    public string? DemoPath { get; init; }

    [CommandOption("--size <WxH>")]
    [Description("Output image size (default 1920x1080).")]
    public string Size { get; init; } = "1920x1080";

    [CommandOption("-o|--out <PATH>")]
    [Description("Output image path (default screenshot.png).")]
    public string Out { get; init; } = "screenshot.png";

    [CommandOption("--format <FMT>")]
    [Description("Output format: png, jpeg, webp (auto-inferred from extension if omitted).")]
    public string? Format { get; init; }

    [CommandOption("--quality <Q>")]
    [Description("JPEG/WebP quality 1..100 (default 92).")]
    public int Quality { get; init; } = 92;

    [CommandOption("--msaa <N>")]
    [Description("MSAA samples (0, 2, 4, 8; default 4).")]
    public int Msaa { get; init; } = 4;

    [CommandOption("--no-shadows")]
    public bool NoShadows { get; init; }

    [CommandOption("--no-fog")]
    public bool NoFog { get; init; }

    [CommandOption("--no-sky")]
    [Description("Disable the 3D sky pass for comparison shots.")]
    public bool NoSky { get; init; }

    [CommandOption("--no-post-process")]
    public bool NoPostProcess { get; init; }

    [CommandOption("--no-particles")]
    public bool NoParticles { get; init; }

    [CommandOption("--debug-watermark")]
    [Description("Stamp the build commit in the upper-right corner.")]
    public bool DebugWatermark { get; init; }

    [CommandOption("--sidecar")]
    [Description("Write JSON metadata sidecar next to the output image.")]
    public bool Sidecar { get; init; }

    [CommandOption("--verbose")]
    public bool Verbose { get; init; }
}

public sealed class RenderCommand : AsyncCommand<RenderSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, RenderSettings settings, CancellationToken cancellationToken)
    {
        var (width, height) = ParseSize(settings.Size);
        var format = ResolveFormat(settings.Format, settings.Out);

        RenderStateSnapshot snapshot;
        if (!string.IsNullOrWhiteSpace(settings.DemoPath))
        {
            var extractor = new DemoStateExtractor();
            snapshot = await extractor.ExtractSnapshotAsync(settings.SelectFrom(settings.DemoPath), cancellationToken);

            if (!string.IsNullOrWhiteSpace(settings.Pos) || !string.IsNullOrWhiteSpace(settings.SetPos))
            {
                var (pos, pitch, yaw, roll, origin) = ResolvePose(settings);
                snapshot = snapshot with
                {
                    Camera = snapshot.Camera with
                    {
                        Position = pos,
                        Origin = origin,
                        Pitch = pitch,
                        Yaw = yaw,
                        Roll = roll,
                    }
                };
            }

            if (settings.Fov.HasValue)
            {
                snapshot = snapshot with { Camera = snapshot.Camera with { VerticalFov = settings.Fov } };
            }
        }
        else
        {
            if (settings.HasSelection)
                throw new ArgumentException("Player and time selectors require --demo.");

            if (string.IsNullOrWhiteSpace(settings.Map))
            {
                throw new ArgumentException("Either --map or --demo must be provided.");
            }

            var (pos, pitch, yaw, roll, origin) = ResolvePose(settings);
            snapshot = new RenderStateSnapshot
            {
                MapName = settings.Map,
                Camera = new CameraSpec
                {
                    Position = pos,
                    Origin = origin,
                    Stance = settings.Stance.Equals("crouching", StringComparison.OrdinalIgnoreCase)
                        ? PlayerStance.Crouching
                        : PlayerStance.Standing,
                    Pitch = pitch,
                    Yaw = yaw,
                    Roll = roll,
                    VerticalFov = settings.Fov
                },
                Viewmodel = new ViewmodelSpec()
            };
        }

        var mapToLoad = !string.IsNullOrWhiteSpace(settings.Map) ? settings.Map : snapshot.MapName;
        var source = Cs2AssetResolver.Resolve(mapToLoad, settings.AssetsPath);
        snapshot = snapshot with { MapName = source.MapName, Viewmodel = ResolveViewmodel(settings, snapshot.Viewmodel) };

        var crosshair = new CrosshairSpec
        {
            ShareCode = settings.CrosshairCode,
            GrenadeReticle = settings.GrenadeCrosshair.ToLowerInvariant() switch
            {
                "on" => GrenadeReticleMode.On,
                "off" => GrenadeReticleMode.Off,
                _ => GrenadeReticleMode.Auto
            },
            KeepUserCrosshair = settings.KeepUserCrosshair,
            ShowGrenadeTickLabels = settings.GrenadeLabels
        };

        var layers = new LayerToggles
        {
            ShowViewmodel = settings.ShowViewmodel,
            ShowCrosshair = settings.ShowCrosshair,
            ShowHud = settings.ShowHud,
            ShowPlayers = settings.ShowPlayers,
            ShowUtility = settings.ShowUtility,
            ShowFlashOverlay = settings.ShowFlash
        };

        var quality = new QualitySpec
        {
            EnableShadows = !settings.NoShadows,
            EnableFog = !settings.NoFog,
            EnableSkybox = !settings.NoSky,
            EnablePostProcess = !settings.NoPostProcess,
            EnableParticles = !settings.NoParticles,
            MsaaSamples = settings.Msaa
        };

        using var session = new HeadlessRenderSession(logger: settings.Verbose ? new StderrLogger() : null);
        session.EnsureMapLoaded(source);
        var frame = session.RenderFrame(snapshot, quality, layers, width, height);
        if (settings.Verbose) Console.Error.WriteLine($"3D sky: {frame.Skybox}");

        SaveComposited(frame, snapshot, crosshair, layers, settings.Out, format, settings.Quality, settings.Sidecar, settings.DebugWatermark);

        foreach (var warn in frame.Warnings)
        {
            Console.Error.WriteLine($"warn: {warn}");
        }

        Console.WriteLine(
            FormattableString.Invariant($"Saved {Path.GetFullPath(settings.Out)} ({width}x{height}, {format}) | map={source.MapName} pos=({snapshot.Camera.Position.X:F1},{snapshot.Camera.Position.Y:F1},{snapshot.Camera.Position.Z:F1}) ang=({snapshot.Camera.Pitch:F1},{snapshot.Camera.Yaw:F1},{snapshot.Camera.Roll:F1}) vm={frame.ActiveViewmodelPath ?? "none"} load={frame.MapLoadTimeMs:F0}ms render={frame.RenderTimeMs:F1}ms"));

        return 0;
    }

    internal static void SaveComposited(
        RenderedFrame frame,
        RenderStateSnapshot snapshot,
        CrosshairSpec crosshair,
        LayerToggles layers,
        string outputPath,
        OutputFormat format,
        int quality,
        bool writeSidecar,
        bool debugWatermark)
    {
        using var bitmap = frame.BottomUp
            ? ImageEncoder.FromRgbaBottomUp(frame.RgbaPixels, frame.Width, frame.Height)
            : ImageEncoder.FromRgbaTopDown(frame.RgbaPixels, frame.Width, frame.Height);

        using (var canvas = new SKCanvas(bitmap))
        {
            if (layers.ShowFlashOverlay && snapshot.FlashAlpha > 0.005f)
            {
                HudOverlay.DrawFlashOverlay(canvas, frame.Width, frame.Height, snapshot.FlashAlpha);
            }

            if (layers.ShowCrosshair)
            {
                CrosshairRenderer.Draw(canvas, frame.Width, frame.Height, crosshair, snapshot.Viewmodel);
            }

            if (layers.ShowHud)
            {
                HudOverlay.DrawMinimalHud(canvas, frame.Width, frame.Height, snapshot);
            }
            if (debugWatermark)
            {
                HudOverlay.DrawBuildWatermark(canvas, frame.Width, frame.Height, BuildInfo.Label);
            }
        }

        ImageEncoder.Save(bitmap, outputPath, format, quality);

        if (writeSidecar)
        {
            var sidecarPath = Path.ChangeExtension(outputPath, ".json");
            var meta = new
            {
                map = snapshot.MapName,
                buildCommit = BuildInfo.Commit,
                buildDirty = BuildInfo.Dirty,
                debugWatermark,
                skybox = frame.Skybox,
                tick = snapshot.Tick,
                requestedTick = snapshot.RequestedTick,
                timeSeconds = snapshot.TimeSeconds,
                round = snapshot.RoundNumber,
                roundTimeSeconds = snapshot.RoundTimeSeconds,
                phase = snapshot.Phase,
                player = snapshot.PlayerName,
                playerSlot = snapshot.FocalPlayer?.Slot,
                steamId = snapshot.FocalPlayer?.SteamId.ToString(CultureInfo.InvariantCulture),
                camera = snapshot.Camera,
                viewmodel = snapshot.Viewmodel,
                activeViewmodelPath = frame.ActiveViewmodelPath,
                resolution = new { width = frame.Width, height = frame.Height },
                glRenderer = frame.GlRenderer,
                glVersion = frame.GlVersion,
                mapLoadTimeMs = frame.MapLoadTimeMs,
                renderTimeMs = frame.RenderTimeMs,
                warnings = frame.Warnings
            };
            File.WriteAllText(sidecarPath, JsonSerializer.Serialize(meta, new JsonSerializerOptions
            {
                WriteIndented = true,
                IncludeFields = true
            }));
        }
    }

    internal static (int Width, int Height) ParseSize(string size)
    {
        var parts = size.Split(['x', 'X'], StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || !int.TryParse(parts[0], out var w) || !int.TryParse(parts[1], out var h) || w < 16 || h < 16)
        {
            throw new FormatException($"Invalid --size '{size}'. Expected format like '1920x1080'.");
        }
        return (w, h);
    }

    internal static OutputFormat ResolveFormat(string? explicitFormat, string path)
    {
        var token = !string.IsNullOrWhiteSpace(explicitFormat)
            ? explicitFormat.Trim().ToLowerInvariant()
            : Path.GetExtension(path).TrimStart('.').ToLowerInvariant();

        return token switch
        {
            "jpg" or "jpeg" => OutputFormat.Jpeg,
            "webp" => OutputFormat.Webp,
            _ => OutputFormat.Png
        };
    }

    internal static ViewmodelActionState ParseViewmodelState(string state) => state.ToLowerInvariant() switch
    {
        "draw" => ViewmodelActionState.Draw,
        "inspect" or "lookat" => ViewmodelActionState.Inspect,
        "pullpin" or "pin" => ViewmodelActionState.PullPin,
        _ => ViewmodelActionState.Idle
    };

    internal static ViewmodelSpec ResolveViewmodel(RenderSettings settings, ViewmodelSpec original)
    {
        if (settings.LeftHand && settings.RightHand)
            throw new FormatException("Choose only one of --left-hand and --right-hand.");

        Vector3? offset = null;
        if (settings.ViewmodelOffset is { } text)
        {
            if (!Source2CameraMath.TryParseVector3(text, out var parsed))
                throw new FormatException("Expected --viewmodel-offset 'x y z'.");
            offset = parsed;
        }

        var overrides = new ViewmodelOverrides
        {
            Item = settings.Item,
            Team = settings.Team?.ToLowerInvariant() switch
            {
                null => null, "ct" => TeamSide.Ct, "t" => TeamSide.T,
                _ => throw new FormatException("Expected --team ct or t.")
            },
            Fov = settings.ViewmodelFov,
            OffsetX = offset?.X,
            OffsetY = offset?.Y,
            OffsetZ = offset?.Z,
            LeftHand = settings.LeftHand || settings.RightHand ? settings.LeftHand : null,
            State = settings.ViewmodelState is { } state ? ParseViewmodelState(state) : null,
            ZoomLevel = settings.Zoom
        };
        return overrides.ApplyTo(original);
    }

    internal static (Vector3 Pos, float Pitch, float Yaw, float Roll, PositionOrigin Origin) ResolvePose(RenderSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.SetPos))
        {
            if (!Source2CameraMath.TryParseSetPosCommand(settings.SetPos, out var sp, out var p, out var y, out var r, out _))
            {
                throw new FormatException($"Could not parse --setpos string '{settings.SetPos}'.");
            }
            return (sp, p, y, r, PositionOrigin.Feet);
        }

        if (string.IsNullOrWhiteSpace(settings.Pos) || !Source2CameraMath.TryParseVector3(settings.Pos, out var pos))
        {
            throw new FormatException("Provide --pos 'x y z' or --setpos 'setpos_exact ...; setang_exact ...'.");
        }

        float pitch = 0, yaw = 0, roll = 0;
        if (!string.IsNullOrWhiteSpace(settings.Ang))
        {
            var parts = settings.Ang.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length >= 1) float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out pitch);
            if (parts.Length >= 2) float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out yaw);
            if (parts.Length >= 3) float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out roll);
        }

        var origin = settings.Origin.Equals("eye", StringComparison.OrdinalIgnoreCase)
            ? PositionOrigin.Eye
            : PositionOrigin.Feet;

        return (pos, pitch, yaw, roll, origin);
    }
}

sealed class StderrLogger : Microsoft.Extensions.Logging.ILogger
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => logLevel >= Microsoft.Extensions.Logging.LogLevel.Warning;
    public void Log<TState>(
        Microsoft.Extensions.Logging.LogLevel logLevel,
        Microsoft.Extensions.Logging.EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        Console.Error.WriteLine($"[vrf {logLevel}] {formatter(state, exception)}");
    }
}
