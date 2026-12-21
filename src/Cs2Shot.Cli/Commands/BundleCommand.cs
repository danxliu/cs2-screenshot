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
            extras =
            [
                "agents/models/tm_professional/tm_professional_varf3.vmdl_c",
                "agents/models/ctm_sas/ctm_sas.vmdl_c"
            ];
            foreach (var item in DefaultWeaponAppearanceProvider.SupportedItems)
            {
                var resolved = provider.Resolve(new ViewmodelSpec { Item = item });
                extras.Add(resolved.WeaponModelPath);
                if (!string.IsNullOrWhiteSpace(resolved.AnimationClipPath))
                {
                    extras.Add(resolved.AnimationClipPath);
                }
            }
        }

        var result = AssetBundler.CreateBundle(
            mapNames,
            settings.OutDir,
            settings.AssetsPath,
            extras,
            msg => Console.WriteLine(msg));

        var mb = result.TotalBytes / (1024.0 * 1024.0);
        Console.WriteLine(
            $"Bundle ready: {result.OutputDirectory} | maps={string.Join(",", result.Maps)} | sharedFiles={result.ExtractedFileCount} | missing={result.MissingReferenceCount} | totalSize={mb:F1} MB");

        return 0;
    }
}
