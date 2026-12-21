using System.ComponentModel;
using System.Text.Json;
using Cs2Shot.Core.Assets;
using Cs2Shot.Core.Models;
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
}

public sealed class BatchCommand : Command<BatchSettings>
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        IncludeFields = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public override int Execute(CommandContext context, BatchSettings settings, CancellationToken cancellationToken)
    {
        if (!File.Exists(settings.InputPath))
        {
            throw new FileNotFoundException($"Batch file not found: '{settings.InputPath}'.", settings.InputPath);
        }

        var lines = File.ReadLines(settings.InputPath)
            .Where(l => !string.IsNullOrWhiteSpace(l) && !l.TrimStart().StartsWith('#'))
            .ToList();

        var requests = lines
            .Select(line => JsonSerializer.Deserialize<RenderRequest>(line, JsonOpts)
                            ?? throw new FormatException($"Invalid JSONL line: {line}"))
            .OrderBy(r => r.Map, StringComparer.OrdinalIgnoreCase) // group by map to reuse warm VRAM cache
            .ToList();

        Directory.CreateDirectory(settings.OutDir);

        using var session = new HeadlessRenderSession();
        var count = 0;
        double totalRenderMs = 0;

        foreach (var req in requests)
        {
            if (string.IsNullOrWhiteSpace(req.Map))
            {
                throw new InvalidOperationException($"Batch item #{count + 1} is missing 'map'.");
            }

            var source = Cs2AssetResolver.Resolve(req.Map, settings.AssetsPath ?? req.AssetsPath);
            session.EnsureMapLoaded(source);

            var snapshot = new RenderStateSnapshot
            {
                MapName = source.MapName,
                Camera = req.Camera,
                Viewmodel = req.Viewmodel
            };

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
                req.Output.WriteMetadataSidecar);

            count++;
            totalRenderMs += frame.RenderTimeMs;

            if (settings.Benchmark)
            {
                Console.WriteLine($"[{count}/{requests.Count}] {source.MapName} -> {outPath} | load={frame.MapLoadTimeMs:F0}ms render={frame.RenderTimeMs:F1}ms");
            }
        }

        Console.WriteLine($"Batch completed: {count} shots rendered | avgRender={(count > 0 ? totalRenderMs / count : 0):F1}ms");
        return 0;
    }
}
