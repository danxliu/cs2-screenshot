using System.ComponentModel;
using Cs2Shot.Core.Abstractions;
using Cs2Shot.Core.Assets;
using Cs2Shot.Core.Models;
using Spectre.Console.Cli;

namespace Cs2Shot.Cli.Commands;

public sealed class BundleSettings : CommandSettings
{
    [CommandOption("-m|--maps <LIST>")]
    [Description("Comma-separated list of maps to bundle (e.g. de_mirage,de_dust2).")]
    public required string Maps { get; init; }

    [CommandOption("-o|--out <DIR>")]
    [Description("Output bundle directory.")]
    public required string OutDir { get; init; }

    [CommandOption("--assets <PATH>")]
    [Description("Source CS2 game/csgo directory (auto-detected if omitted).")]
    public string? AssetsPath { get; init; }

    [CommandOption("--include-viewmodels")]
    [Description("Seed default CS2 weapon/grenade/knife models into the bundle.")]
    public bool IncludeViewmodels { get; init; }
}

public sealed class BundleCommand : Command<BundleSettings>
{
    public override int Execute(CommandContext context, BundleSettings settings, CancellationToken cancellationToken)
    {
        var mapNames = settings.Maps
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        List<string>? extras = null;
        if (settings.IncludeViewmodels)
        {
            var provider = new DefaultWeaponAppearanceProvider();
            var resources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in DefaultWeaponAppearanceProvider.SupportedItems)
            foreach (var team in Enum.GetValues<TeamSide>())
            foreach (var state in Enum.GetValues<ViewmodelActionState>())
            {
                var resolved = provider.Resolve(new ViewmodelSpec { Item = item, Team = team, State = state });
                resources.Add(resolved.ArmsModelPath);
                resources.Add(resolved.WeaponModelPath);
                if (!string.IsNullOrWhiteSpace(resolved.AnimationClipPath))
                {
                    resources.Add(resolved.AnimationClipPath);
                }
            }

            SeedWorldAnimationClips(resources);
            extras = [.. resources];
        }

        var result = AssetBundler.CreateBundle(
            mapNames,
            settings.OutDir,
            settings.AssetsPath,
            extras,
            msg => Console.WriteLine(msg));

        var mb = result.TotalBytes / (1024.0 * 1024.0);
        Console.WriteLine(
            FormattableString.Invariant($"Bundle ready: {result.OutputDirectory} | maps={string.Join(",", result.Maps)} | sharedFiles={result.ExtractedFileCount} | missing={result.MissingReferenceCount} | totalSize={mb:F1} MB"));

        return 0;
    }

    private static void SeedWorldAnimationClips(HashSet<string> resources)
    {
        string[] allCategories = ["knife", "pistol", "grenade", "rifle"];
        foreach (var category in allCategories)
        {
            var prefix = $"animation/anims/world/{category}/_default_{category}";
            resources.Add($"{prefix}/idle_{category}.vnmclip");
            resources.Add($"{prefix}/idle_crouch_{category}.vnmclip");
        }

        string[] directionalCategories = ["knife", "pistol", "rifle"];
        string[] eightWay = ["n", "ne", "e", "se", "s", "sw", "w", "nw"];
        string[] fourWay = ["n", "e", "s", "w"];
        foreach (var category in directionalCategories)
        {
            var prefix = $"animation/anims/world/{category}/_default_{category}";
            resources.Add($"{prefix}/inair_stand_{category}.vnmclip");
            resources.Add($"{prefix}/inair_crouch_stand_{category}.vnmclip");

            foreach (var dir4 in fourWay)
            {
                resources.Add($"{prefix}/inair_{dir4}_{category}.vnmclip");
                resources.Add($"{prefix}/inair_crouch_{dir4}_{category}.vnmclip");
            }

            foreach (var dir8 in eightWay)
            {
                resources.Add($"{prefix}/crouch_{dir8}_{category}.vnmclip");
                resources.Add($"{prefix}/walk_{dir8}_{category}.vnmclip");
                resources.Add($"{prefix}/run_{dir8}_{category}.vnmclip");
            }
        }
    }
}
