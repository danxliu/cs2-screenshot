using System.Collections.Immutable;
using Cs2Shot.Core.Models;

namespace Cs2Shot.Core.Assets;

/// <summary>
/// The resolved world-character asset for a player, including the source identity and
/// any non-fatal resolution diagnostics.
/// </summary>
public sealed record ResolvedWorldPlayerAppearance
{
    /// <summary>Compiled Source 2 character model resource, relative to the CS2 asset root.</summary>
    public required string CharacterModelPath { get; init; }

    public required TeamSide Team { get; init; }
    public ushort AgentDefinitionIndex { get; init; }
    public string? RequestedAgentModel { get; init; }
    public bool UsedTeamFallback { get; init; }

    /// <summary>Warnings encountered while resolving; empty for a recognized model or default agent.</summary>
    public ImmutableArray<string> Warnings { get; init; } = [];
}

/// <summary>Resolves player snapshots to world-character assets without depending on demo parsing.</summary>
public interface IWorldPlayerAppearanceProvider
{
    ResolvedWorldPlayerAppearance Resolve(PlayerSnapshot player);
}

/// <summary>
/// Resolves installed CS2 character model identifiers to compiled world-model paths.
/// AgentModel is preferred; optional definition-index mappings allow a caller with a
/// version-specific item catalog to provide exact mappings without coupling this layer
/// to a demo parser or a particular items_game version.
/// </summary>
public sealed class DefaultWorldPlayerAppearanceProvider : IWorldPlayerAppearanceProvider
{
    private const string CtDefaultModel = "agents/models/ctm_sas/ctm_sas.vmdl_c";
    private const string TDefaultModel = "agents/models/tm_professional/tm_professional_varf3.vmdl_c";

    // These are model stems present in the installed pak01_dir.vpk. Store paths here so
    // shorthand names and resource paths both resolve to an asset known to ship with CS2.
    private static readonly ImmutableDictionary<string, string> ModelPaths = BuildModelPaths();
    private readonly ImmutableDictionary<ushort, string> _definitionModels;

    public DefaultWorldPlayerAppearanceProvider(IReadOnlyDictionary<ushort, string>? agentDefinitionModels = null)
    {
        var definitions = ImmutableDictionary.CreateBuilder<ushort, string>();
        if (agentDefinitionModels is not null)
        {
            foreach (var (definitionIndex, modelIdentifier) in agentDefinitionModels)
            {
                if (!TryResolveModelPath(modelIdentifier, out var modelPath))
                {
                    throw new ArgumentException(
                        $"Agent definition {definitionIndex} maps to an unknown CS2 character model '{modelIdentifier}'.",
                        nameof(agentDefinitionModels));
                }

                definitions[definitionIndex] = modelPath;
            }
        }

        _definitionModels = definitions.ToImmutable();
    }

    public ResolvedWorldPlayerAppearance Resolve(PlayerSnapshot player)
    {
        ArgumentNullException.ThrowIfNull(player);

        var fallbackPath = player.Team == TeamSide.Ct ? CtDefaultModel : TDefaultModel;
        var warnings = ImmutableArray.CreateBuilder<string>();
        string? selectedPath = null;
        var usedFallback = false;

        if (!string.IsNullOrWhiteSpace(player.AgentModel))
        {
            if (TryResolveModelPath(player.AgentModel, out var modelPath))
            {
                selectedPath = modelPath;
            }
            else if (_definitionModels.TryGetValue(player.AgentDefinitionIndex, out var definitionPath))
            {
                selectedPath = definitionPath;
                warnings.Add(
                    $"Agent model '{player.AgentModel}' was not recognized; used the model mapped to agent definition {player.AgentDefinitionIndex}.");
            }
            else
            {
                warnings.Add(
                    $"Agent model '{player.AgentModel}' (definition {player.AgentDefinitionIndex}) was not recognized; using the {TeamName(player.Team)} default character.");
                usedFallback = true;
            }
        }
        else if (_definitionModels.TryGetValue(player.AgentDefinitionIndex, out var definitionModelPath))
        {
            selectedPath = definitionModelPath;
        }
        else if (player.AgentDefinitionIndex != 0)
        {
            warnings.Add(
                $"Agent definition {player.AgentDefinitionIndex} has no model mapping; using the {TeamName(player.Team)} default character.");
            usedFallback = true;
        }

        if (selectedPath is null)
        {
            selectedPath = fallbackPath;
        }

        return new ResolvedWorldPlayerAppearance
        {
            CharacterModelPath = selectedPath,
            Team = player.Team,
            AgentDefinitionIndex = player.AgentDefinitionIndex,
            RequestedAgentModel = player.AgentModel,
            UsedTeamFallback = usedFallback,
            Warnings = warnings.ToImmutable()
        };
    }

    /// <summary>All model identifiers recognized by this provider, in compiled resource-path form.</summary>
    public static IReadOnlyCollection<string> SupportedModelPaths => ModelPaths.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static bool TryResolveModelPath(string? identifier, out string modelPath)
    {
        modelPath = string.Empty;
        if (string.IsNullOrWhiteSpace(identifier))
        {
            return false;
        }

        var normalized = identifier.Trim().Replace('\\', '/').ToLowerInvariant();
        if (normalized.StartsWith("agents/models/", StringComparison.Ordinal))
        {
            normalized = normalized["agents/models/".Length..];
        }

        if (normalized.EndsWith(".vmdl_c", StringComparison.Ordinal))
        {
            normalized = normalized[..^".vmdl_c".Length];
        }
        else if (normalized.EndsWith(".vmdl", StringComparison.Ordinal))
        {
            normalized = normalized[..^".vmdl".Length];
        }

        if (ModelPaths.TryGetValue(normalized, out modelPath!))
        {
            return true;
        }

        // Some demo sources expose just the model filename rather than the parent folder.
        var slash = normalized.LastIndexOf('/');
        return slash >= 0 && ModelPaths.TryGetValue(normalized[(slash + 1)..], out modelPath!);
    }

    private static ImmutableDictionary<string, string> BuildModelPaths()
    {
        var paths = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.OrdinalIgnoreCase);
        Add("ctm_diver", "ctm_diver/ctm_diver_varianta");
        Add("ctm_diver_variantb", "ctm_diver/ctm_diver_variantb");
        Add("ctm_diver_variantc", "ctm_diver/ctm_diver_variantc");
        Add("ctm_fbi", "ctm_fbi/ctm_fbi");
        Add("ctm_fbi_variantb", "ctm_fbi/ctm_fbi_variantb");
        Add("ctm_fbi_variantd", "ctm_fbi/ctm_fbi_variantd");
        Add("ctm_fbi_variante", "ctm_fbi/ctm_fbi_variante");
        Add("ctm_fbi_variantf", "ctm_fbi/ctm_fbi_variantf");
        Add("ctm_fbi_varianth", "ctm_fbi/ctm_fbi_varianth");
        Add("ctm_gendarmerie_varianta", "ctm_gendarmerie/ctm_gendarmerie_varianta");
        Add("ctm_gendarmerie_variantc", "ctm_gendarmerie/ctm_gendarmerie_variantc");
        Add("ctm_gendarmerie_variantd", "ctm_gendarmerie/ctm_gendarmerie_variantd");
        Add("ctm_gendarmerie_variante", "ctm_gendarmerie/ctm_gendarmerie_variante");
        Add("ctm_sas", "ctm_sas/ctm_sas");
        Add("ctm_st6_variantg", "ctm_st6/ctm_st6_variantg");
        Add("ctm_st6_varianti", "ctm_st6/ctm_st6_varianti");
        Add("ctm_st6_variantl", "ctm_st6/ctm_st6_variantl");
        Add("ctm_st6_variantm", "ctm_st6/ctm_st6_variantm");
        Add("ctm_st6_variantn", "ctm_st6/ctm_st6_variantn");
        Add("ctm_swat_variante", "ctm_swat/ctm_swat_variante");
        Add("ctm_swat_variantf", "ctm_swat/ctm_swat_variantf");
        Add("ctm_swat_variantk", "ctm_swat/ctm_swat_variantk");
        Add("tm_balkan_variantg", "tm_balkan/tm_balkan_variantg");
        Add("tm_balkan_varianti", "tm_balkan/tm_balkan_varianti");
        Add("tm_balkan_variantj", "tm_balkan/tm_balkan_variantj");
        Add("tm_balkan_variantk", "tm_balkan/tm_balkan_variantk");
        Add("tm_jungle_raider_variantb", "tm_jungle_raider/tm_jungle_raider_variantb");
        Add("tm_jungle_raider_variantb2", "tm_jungle_raider/tm_jungle_raider_variantb2");
        Add("tm_jungle_raider_variantc", "tm_jungle_raider/tm_jungle_raider_variantc");
        Add("tm_jungle_raider_variante", "tm_jungle_raider/tm_jungle_raider_variante");
        Add("tm_jungle_raider_variantf", "tm_jungle_raider/tm_jungle_raider_variantf");
        Add("tm_jungle_raider_variantf2", "tm_jungle_raider/tm_jungle_raider_variantf2");
        Add("tm_leet_variantf", "tm_leet/tm_leet_variantf");
        Add("tm_phoenix", "tm_phoenix/tm_phoenix");
        Add("tm_phoenix_varianta", "tm_phoenix/tm_phoenix_varianta");
        Add("tm_phoenix_variantb", "tm_phoenix/tm_phoenix_variantb");
        Add("tm_phoenix_variantc", "tm_phoenix/tm_phoenix_variantc");
        Add("tm_phoenix_variantd", "tm_phoenix/tm_phoenix_variantd");
        Add("tm_phoenix_variantf", "tm_phoenix/tm_phoenix_variantf");
        Add("tm_phoenix_variantg", "tm_phoenix/tm_phoenix_variantg");
        Add("tm_phoenix_varianth", "tm_phoenix/tm_phoenix_varianth");
        Add("tm_phoenix_varianti", "tm_phoenix/tm_phoenix_varianti");
        Add("tm_professional_varf", "tm_professional/tm_professional_varf");
        Add("tm_professional_varf1", "tm_professional/tm_professional_varf1");
        Add("tm_professional_varf2", "tm_professional/tm_professional_varf2");
        Add("tm_professional_varf3", "tm_professional/tm_professional_varf3");
        Add("tm_professional_varf4", "tm_professional/tm_professional_varf4");
        Add("tm_professional_varf5", "tm_professional/tm_professional_varf5");

        // Folder/base names reported by some parsers select the game's conventional model variant.
        paths["ctm_diver"] = ToAssetPath("ctm_diver/ctm_diver_varianta");
        paths["tm_balkan"] = ToAssetPath("tm_balkan/tm_balkan_variantg");
        paths["tm_jungle_raider"] = ToAssetPath("tm_jungle_raider/tm_jungle_raider_variantb");
        paths["tm_leet"] = ToAssetPath("tm_leet/tm_leet_variantf");
        paths["tm_professional"] = ToAssetPath("tm_professional/tm_professional_varf3");
        return paths.ToImmutable();

        void Add(string alias, string stem) => paths[alias] = ToAssetPath(stem);
    }

    private static string ToAssetPath(string modelStem) => $"agents/models/{modelStem}.vmdl_c";

    private static string TeamName(TeamSide team) => team == TeamSide.Ct ? "CT" : "T";
}
