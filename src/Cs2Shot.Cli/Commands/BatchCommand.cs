using System.ComponentModel;
using System.Text.Json;
using Cs2Shot.Core.Assets;
using Cs2Shot.Core.Models;
using Cs2Shot.Demo;
using Cs2Shot.Renderer.Scene;
using Spectre.Console.Cli;

namespace Cs2Shot.Cli.Commands;

public sealed class BatchSettings : CommandSettings
{
    [CommandOption("-i|--input <PATH>")]
    [Description("Path to a JSONL file containing one RenderRequest JSON object per line.")]
    public required string InputPath { get; init; }

    [CommandOption("-o|--out-dir <DIR>")]
    [Description("Base directory for relative output paths.")]
    public string OutDir { get; init; } = ".";

    [CommandOption("--assets <PATH>")]
    [Description("Override assets directory (CS2 game/csgo or bundle) for all requests.")]
    public string? AssetsPath { get; init; }

    [CommandOption("--benchmark")]
    [Description("Print per-shot cold/warm timing summary.")]
    public bool Benchmark { get; init; }

    [CommandOption("--debug-watermark")]
    [Description("Stamp the build commit on every frame.")]
    public bool DebugWatermark { get; init; }
}

public sealed class BatchCommand : AsyncCommand<BatchSettings>
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        IncludeFields = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    private sealed record DemoFields(ViewmodelOverrides? Viewmodel);

    internal static async Task<(RenderRequest Request, RenderStateSnapshot Snapshot)> PrepareAsync(
        string line, IDemoStateProvider provider, CancellationToken ct)
    {
        var req = JsonSerializer.Deserialize<RenderRequest>(line, JsonOpts)
                  ?? throw new FormatException("Invalid batch request.");
        if (req.Demo is { } demo)
        {
            var snapshot = await provider.ExtractSnapshotAsync(demo, ct);
            // ViewmodelSpec has non-null defaults; only apply fields actually supplied in JSON.
            var overrides = JsonSerializer.Deserialize<DemoFields>(line, JsonOpts)?.Viewmodel;
            return (req, snapshot with
            {
                MapName = string.IsNullOrWhiteSpace(req.Map) ? snapshot.MapName : req.Map,
                Camera = snapshot.Camera with { VerticalFov = req.Camera.VerticalFov ?? snapshot.Camera.VerticalFov },
                Viewmodel = overrides?.ApplyTo(snapshot.Viewmodel) ?? snapshot.Viewmodel
            });
        }

        if (string.IsNullOrWhiteSpace(req.Map)) throw new FormatException("Batch item requires 'map' or 'demo'.");
        return (req, new RenderStateSnapshot { MapName = req.Map, Camera = req.Camera, Viewmodel = req.Viewmodel });
    }

    public override async Task<int> ExecuteAsync(CommandContext context, BatchSettings settings, CancellationToken cancellationToken)
    {
        if (!File.Exists(settings.InputPath))
        {
            throw new FileNotFoundException($"Batch file not found: '{settings.InputPath}'.", settings.InputPath);
        }

        // Resolve demo maps before grouping and keep all OpenGL work on one thread.
        var provider = new DemoStateExtractor();
        var requests = new List<(RenderRequest Request, RenderStateSnapshot Snapshot)>();
        foreach (var line in File.ReadLines(settings.InputPath))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')) continue;
            requests.Add(await PrepareAsync(line, provider, cancellationToken));
        }

        Directory.CreateDirectory(settings.OutDir);

        using var session = new HeadlessRenderSession();
        var count = 0;
        double totalRenderMs = 0;

        foreach (var (req, state) in requests.OrderBy(r => r.Snapshot.MapName, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = Cs2AssetResolver.Resolve(state.MapName, settings.AssetsPath ?? req.AssetsPath);
            session.EnsureMapLoaded(source);
            var snapshot = state with { MapName = source.MapName };

            var frame = session.RenderFrame(snapshot, req.Quality, req.Layers, req.Output.Width, req.Output.Height);
            var outPath = Path.IsPathRooted(req.Output.Path)
                ? req.Output.Path
                : Path.Combine(settings.OutDir, req.Output.Path);

            RenderCommand.SaveComposited(
                frame,
                snapshot,
                req.Crosshair,
                req.Layers,
                outPath,
                req.Output.Format,
                req.Output.Quality,
                req.Output.WriteMetadataSidecar,
                settings.DebugWatermark || req.Output.DebugWatermark);

            foreach (var warning in frame.Warnings) Console.Error.WriteLine($"warn: {outPath}: {warning}");

            count++;
            totalRenderMs += frame.RenderTimeMs;

            if (settings.Benchmark)
            {
                Console.WriteLine(FormattableString.Invariant($"[{count}/{requests.Count}] {source.MapName} -> {outPath} | load={frame.MapLoadTimeMs:F0}ms render={frame.RenderTimeMs:F1}ms"));
            }
        }

        Console.WriteLine(FormattableString.Invariant($"Batch completed: {count} shots rendered | avgRender={(count > 0 ? totalRenderMs / count : 0):F1}ms"));
        return 0;
    }
}
