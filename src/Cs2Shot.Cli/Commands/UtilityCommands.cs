using System.ComponentModel;
using System.Text.Json;
using Cs2Shot.Core.Assets;
using Cs2Shot.Core.Crosshair;
using Cs2Shot.Demo;
using Cs2Shot.Parity;
using SkiaSharp;
using Spectre.Console.Cli;
using ValvePak;

namespace Cs2Shot.Cli.Commands;

public sealed class MapsSettings : CommandSettings
{
    [CommandOption("--assets <PATH>")]
    public string? AssetsPath { get; init; }
}

public sealed class MapsCommand : Command<MapsSettings>
{
    public override int Execute(CommandContext context, MapsSettings settings, CancellationToken cancellationToken)
    {
        var maps = Cs2AssetResolver.ListMaps(settings.AssetsPath);
        if (maps.Count == 0)
        {
            Console.Error.WriteLine("No maps found. Pass --assets <path-to-csgo-or-bundle>.");
            return 1;
        }

        foreach (var m in maps)
        {
            Console.WriteLine(m);
        }
        return 0;
    }
}

public sealed class DecodeCrosshairSettings : CommandSettings
{
    [CommandArgument(0, "<CODE>")]
    public required string Code { get; init; }
}

public sealed class DecodeCrosshairCommand : Command<DecodeCrosshairSettings>
{
    public override int Execute(CommandContext context, DecodeCrosshairSettings settings, CancellationToken cancellationToken)
    {
        var cfg = CrosshairShareCode.Decode(settings.Code);
        Console.WriteLine(JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
}

public sealed class InspectDemoSettings : DemoSelectionSettings
{
    [CommandArgument(0, "<DEMO>")]
    public required string DemoPath { get; init; }

    [CommandOption("--snapshot")]
    [Description("Print the full world state as JSON. Implied by player or time selection.")]
    public bool Snapshot { get; init; }
}

public sealed class InspectDemoCommand : AsyncCommand<InspectDemoSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, InspectDemoSettings settings, CancellationToken cancellationToken)
    {
        var extractor = new DemoStateExtractor();
        if (settings.Snapshot || settings.HasSelection)
        {
            var snapshot = await extractor.ExtractSnapshotAsync(settings.SelectFrom(settings.DemoPath), cancellationToken);
            Console.WriteLine(JsonSerializer.Serialize(snapshot, new JsonSerializerOptions
            {
                WriteIndented = true,
                IncludeFields = true,
                Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
            }));
            return 0;
        }

        var summary = await extractor.InspectAsync(settings.DemoPath, cancellationToken);
        Console.WriteLine(JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
}

public sealed class DiffImagesSettings : CommandSettings
{
    [CommandArgument(0, "<IMAGE_A>")]
    public required string ImageA { get; init; }

    [CommandArgument(1, "<IMAGE_B>")]
    public required string ImageB { get; init; }

    [CommandOption("--heatmap <PATH>")]
    public string? HeatmapPath { get; init; }
}

public sealed class DiffImagesCommand : Command<DiffImagesSettings>
{
    public override int Execute(CommandContext context, DiffImagesSettings settings, CancellationToken cancellationToken)
    {
        using var a = SKBitmap.Decode(settings.ImageA) ?? throw new InvalidDataException($"Cannot decode image '{settings.ImageA}'.");
        using var b = SKBitmap.Decode(settings.ImageB) ?? throw new InvalidDataException($"Cannot decode image '{settings.ImageB}'.");
        var metrics = ImageDiff.Compare(a, b, settings.HeatmapPath);
        Console.WriteLine(JsonSerializer.Serialize(metrics, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
}

public sealed class FindAssetsSettings : CommandSettings
{
    [CommandArgument(0, "<FILTER>")]
    public required string Filter { get; init; }

    [CommandOption("--assets <PATH>")]
    public string? AssetsPath { get; init; }

    [CommandOption("--limit <N>")]
    public int Limit { get; init; } = 40;
}

public sealed class FindAssetsCommand : Command<FindAssetsSettings>
{
    public override int Execute(CommandContext context, FindAssetsSettings settings, CancellationToken cancellationToken)
    {
        var root = settings.AssetsPath ?? Cs2AssetResolver.AutoDetectCs2Directory()
                   ?? throw new DirectoryNotFoundException("CS2 directory not found.");
        var pakPath = Path.Combine(root, "pak01_dir.vpk");
        using var pak = new Package();
        pak.Read(pakPath);

        var shown = 0;
        foreach (var (_, entries) in pak.Entries ?? [])
        {
            foreach (var e in entries)
            {
                var p = e.GetFullPath();
                if (p.Contains(settings.Filter, StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine(p);
                    if (++shown >= settings.Limit) return 0;
                }
            }
        }
        return 0;
    }
}
