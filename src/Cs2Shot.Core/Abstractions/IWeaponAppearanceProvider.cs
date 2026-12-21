using Cs2Shot.Core.Models;

namespace Cs2Shot.Core.Abstractions;

public sealed record ResolvedWeaponAppearance
{
    public required string WeaponModelPath { get; init; }
    public required string ArmsModelPath { get; init; }
    public string? AnimationClipPath { get; init; }
    public string? MaterialOverridePath { get; init; }
    public float? WearFloat { get; init; }
    public int? PatternSeed { get; init; }
}

/// <summary>
/// Extension point separating weapon/glove material resolution from the viewmodel render pass.
/// v1 uses DefaultWeaponAppearanceProvider; future versions can plug in a PaintKitAppearanceProvider
/// backed by CS2's items_game.txt and .vcompmat_c composite materials without altering rendering passes.
/// </summary>
public interface IWeaponAppearanceProvider
{
    ResolvedWeaponAppearance Resolve(ViewmodelSpec viewmodel);
}

public sealed class DefaultWeaponAppearanceProvider : IWeaponAppearanceProvider
{
    private static readonly Dictionary<string, string> WeaponModelMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["weapon_ak47"] = "weapons/models/ak47/weapon_rif_ak47.vmdl_c",
        ["weapon_aug"] = "weapons/models/aug/weapon_rif_aug.vmdl_c",
        ["weapon_m4a1"] = "weapons/models/m4a4/weapon_rif_m4a4.vmdl_c",
        ["weapon_m4a1_silencer"] = "weapons/models/m4a1_silencer/weapon_rif_m4a1_silencer.vmdl_c",
        ["weapon_awp"] = "weapons/models/awp/weapon_snip_awp.vmdl_c",
        ["weapon_ssg08"] = "weapons/models/ssg08/weapon_snip_ssg08.vmdl_c",
        ["weapon_g3sg1"] = "weapons/models/g3sg1/weapon_snip_g3sg1.vmdl_c",
        ["weapon_scar20"] = "weapons/models/scar20/weapon_snip_scar20.vmdl_c",
        ["weapon_sg556"] = "weapons/models/sg556/weapon_rif_sg556.vmdl_c",
        ["weapon_deagle"] = "weapons/models/deagle/weapon_pist_deagle.vmdl_c",
        ["weapon_usp_silencer"] = "weapons/models/usp_silencer/weapon_pist_usp_silencer.vmdl_c",
        ["weapon_glock"] = "weapons/models/glock18/weapon_pist_glock18.vmdl_c",
        ["weapon_p250"] = "weapons/models/p250/weapon_pist_p250.vmdl_c",
        ["weapon_hkp2000"] = "weapons/models/hkp2000/weapon_pist_hkp2000.vmdl_c",
        ["weapon_fiveseven"] = "weapons/models/fiveseven/weapon_pist_fiveseven.vmdl_c",
        ["weapon_elite"] = "weapons/models/elite/weapon_pist_elite.vmdl_c",
        ["weapon_cz75a"] = "weapons/models/cz75a/weapon_pist_cz75a.vmdl_c",
        ["weapon_revolver"] = "weapons/models/revolver/weapon_pist_revolver.vmdl_c",
        ["weapon_taser"] = "weapons/models/taser/weapon_pist_taser.vmdl_c",
        ["weapon_tec9"] = "weapons/models/tec9/weapon_pist_tec9.vmdl_c",
        ["weapon_mp9"] = "weapons/models/mp9/weapon_smg_mp9.vmdl_c",
        ["weapon_mp7"] = "weapons/models/mp7/weapon_smg_mp7.vmdl_c",
        ["weapon_mp5sd"] = "weapons/models/mp5sd/weapon_smg_mp5sd.vmdl_c",
        ["weapon_mac10"] = "weapons/models/mac10/weapon_smg_mac10.vmdl_c",
        ["weapon_ump45"] = "weapons/models/ump45/weapon_smg_ump45.vmdl_c",
        ["weapon_p90"] = "weapons/models/p90/weapon_smg_p90.vmdl_c",
        ["weapon_bizon"] = "weapons/models/bizon/weapon_smg_bizon.vmdl_c",
        ["weapon_m249"] = "weapons/models/m249/weapon_mach_m249.vmdl_c",
        ["weapon_negev"] = "weapons/models/negev/weapon_mach_negev.vmdl_c",
        ["weapon_mag7"] = "weapons/models/mag7/weapon_shot_mag7.vmdl_c",
        ["weapon_nova"] = "weapons/models/nova/weapon_shot_nova.vmdl_c",
        ["weapon_sawedoff"] = "weapons/models/sawedoff/weapon_shot_sawedoff.vmdl_c",
        ["weapon_xm1014"] = "weapons/models/xm1014/weapon_shot_xm1014.vmdl_c",
        ["weapon_galilar"] = "weapons/models/galilar/weapon_rif_galilar.vmdl_c",
        ["weapon_famas"] = "weapons/models/famas/weapon_rif_famas.vmdl_c",
        ["weapon_smokegrenade"] = "weapons/models/grenade/smokegrenade/weapon_smokegrenade.vmdl_c",
        ["weapon_flashbang"] = "weapons/models/grenade/flashbang/weapon_flashbang.vmdl_c",
        ["weapon_hegrenade"] = "weapons/models/grenade/hegrenade/weapon_hegrenade.vmdl_c",
        ["weapon_molotov"] = "weapons/models/grenade/molotov/weapon_molotov.vmdl_c",
        ["weapon_incgrenade"] = "weapons/models/grenade/incendiary/weapon_incendiarygrenade.vmdl_c",
        ["weapon_decoy"] = "weapons/models/grenade/decoy/weapon_decoy.vmdl_c",
        ["weapon_c4"] = "weapons/models/c4/weapon_c4.vmdl_c",
        ["weapon_knife"] = "weapons/models/knife/knife_default_ct/weapon_knife_default_ct.vmdl_c",
        ["weapon_knife_t"] = "weapons/models/knife/knife_default_t/weapon_knife_default_t.vmdl_c",
    };

    private static readonly Dictionary<string, (string Idle, string Draw, string Inspect, string? PullPin)> AnimMap =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["weapon_ak47"] = (
                "animation/anims/viewmodel/rifle/rifle_ak/idle_ak.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_ak/draw_ak.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_ak/lookat01_ak.vnmclip_c",
                null),
            ["weapon_m4a1"] = (
                "animation/anims/viewmodel/rifle/rifle_m4a4/idle_m4a4.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_m4a4/draw_m4a4.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_m4a4/lookat01_m4a4.vnmclip_c",
                null),
            ["weapon_m4a1_silencer"] = (
                "animation/anims/viewmodel/rifle/_default_rifle/idle_rifle.vnmclip_c",
                "animation/anims/viewmodel/rifle/_default_rifle/draw_rifle.vnmclip_c",
                "animation/anims/viewmodel/rifle/_default_rifle/lookat01_rifle.vnmclip_c",
                null),
            ["weapon_awp"] = (
                "animation/anims/viewmodel/rifle/rifle_awp/idle_awp.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_awp/draw_awp.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_awp/lookat01_awp.vnmclip_c",
                null),
            ["weapon_ssg08"] = (
                "animation/anims/viewmodel/rifle/rifle_ssg08/idle_ssg08.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_ssg08/draw_ssg08.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_ssg08/lookat01_ssg08.vnmclip_c",
                null),
            ["weapon_galilar"] = (
                "animation/anims/viewmodel/rifle/rifle_galilar/idle_galilar.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_galilar/draw_galilar.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_galilar/lookat01_galilar.vnmclip_c",
                null),
            ["weapon_famas"] = (
                "animation/anims/viewmodel/rifle/rifle_famas/idle_famas.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_famas/draw_famas.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_famas/lookat01_famas.vnmclip_c",
                null),
            ["weapon_mp9"] = (
                "animation/anims/viewmodel/rifle/rifle_mp9/idle_mp9.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_mp9/draw_mp9.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_mp9/lookat01_mp9.vnmclip_c",
                null),
            ["weapon_mac10"] = (
                "animation/anims/viewmodel/rifle/rifle_mac10/idle_mac10.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_mac10/draw_mac10.vnmclip_c",
                "animation/anims/viewmodel/rifle/rifle_mac10/lookat01_mac10.vnmclip_c",
                null),
            ["weapon_deagle"] = (
                "animation/anims/viewmodel/pistol/pistol_deagle/idle_deagle.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_deagle/draw_deagle.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_deagle/lookat01_deagle.vnmclip_c",
                null),
            ["weapon_usp_silencer"] = (
                "animation/anims/viewmodel/pistol/_default_pistol/idle_pistol.vnmclip_c",
                "animation/anims/viewmodel/pistol/_default_pistol/draw_silenced_pistol.vnmclip_c",
                "animation/anims/viewmodel/pistol/_default_pistol/lookat01_pistol.vnmclip_c",
                null),
            ["weapon_glock"] = (
                "animation/anims/viewmodel/pistol/pistol_glock18/idle_glock.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_glock18/draw_glock.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_glock18/lookat01_glock.vnmclip_c",
                null),
            ["weapon_p250"] = (
                "animation/anims/viewmodel/pistol/pistol_p250/idle_p250.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_p250/draw_p250.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_p250/lookat01_p250.vnmclip_c",
                null),
            ["weapon_fiveseven"] = (
                "animation/anims/viewmodel/pistol/pistol_fiveseven/idle_fiveseven.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_fiveseven/draw_fiveseven.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_fiveseven/lookat01_fiveseven.vnmclip_c",
                null),
            ["weapon_tec9"] = (
                "animation/anims/viewmodel/pistol/pistol_tec9/idle_tec9.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_tec9/draw_tec9.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_tec9/lookat01_tec9.vnmclip_c",
                null),
            ["weapon_hkp2000"] = (
                "animation/anims/viewmodel/pistol/pistol_hkp2000/idle_hkp.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_hkp2000/draw_hkp.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_hkp2000/lookat01_hkp.vnmclip_c",
                null),
            ["weapon_cz75a"] = (
                "animation/anims/viewmodel/pistol/pistol_cz75a/idle_cz75a.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_cz75a/draw_cz75a.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_cz75a/lookat01_cz75a.vnmclip_c",
                null),
            ["weapon_elite"] = (
                "animation/anims/viewmodel/pistol/pistol_elite/idle_elite.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_elite/draw_elite.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_elite/lookat01_elite.vnmclip_c",
                null),
            ["weapon_revolver"] = (
                "animation/anims/viewmodel/pistol/pistol_revolver/idle_revolver.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_revolver/draw_revolver.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_revolver/lookat01_revolver.vnmclip_c",
                null),
            ["weapon_taser"] = (
                "animation/anims/viewmodel/pistol/pistol_taser/idle_taser.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_taser/draw_taser.vnmclip_c",
                "animation/anims/viewmodel/pistol/pistol_taser/lookat01_taser.vnmclip_c",
                null),
            ["weapon_smokegrenade"] = (
                "animation/anims/viewmodel/grenade/grenade_smokegrenade/idle_smoke.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/draw_grenade.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/lookat01_grenade.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/pullpin_grenade.vnmclip_c"),
            ["weapon_flashbang"] = (
                "animation/anims/viewmodel/grenade/grenade_flashbang/idle_flashbang.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/draw_grenade.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/lookat01_grenade.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/pullpin_grenade.vnmclip_c"),
            ["weapon_hegrenade"] = (
                "animation/anims/viewmodel/grenade/grenade_hegrenade/idle_hegrenade.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/draw_grenade.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/lookat01_grenade.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/pullpin_grenade.vnmclip_c"),
            ["weapon_molotov"] = (
                "animation/anims/viewmodel/grenade/grenade_molotov/idle_molotov.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/draw_grenade.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/lookat01_grenade.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/pullpin_grenade.vnmclip_c"),
            ["weapon_incgrenade"] = (
                "animation/anims/viewmodel/grenade/grenade_incendiary/idle_incendiary.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/draw_grenade.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/lookat01_grenade.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/pullpin_grenade.vnmclip_c"),
            ["weapon_decoy"] = (
                "animation/anims/viewmodel/grenade/_default_grenade/idle_grenade.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/draw_grenade.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/lookat01_grenade.vnmclip_c",
                "animation/anims/viewmodel/grenade/_default_grenade/pullpin_grenade.vnmclip_c"),
            ["weapon_c4"] = (
                "animation/anims/viewmodel/equipment/c4/idle_c4.vnmclip_c",
                "animation/anims/viewmodel/equipment/c4/idle_c4.vnmclip_c",
                "animation/anims/viewmodel/equipment/c4/idle_c4.vnmclip_c",
                null),
            ["weapon_knife"] = (
                "animation/anims/viewmodel/knife/_default_knife/idle_knife.vnmclip_c",
                "animation/anims/viewmodel/knife/_default_knife/idle_knife.vnmclip_c",
                "animation/anims/viewmodel/knife/_default_knife/idle_knife.vnmclip_c",
                null),
            ["weapon_knife_t"] = (
                "animation/anims/viewmodel/knife/knife_default_t/idle_default_t.vnmclip_c",
                "animation/anims/viewmodel/knife/knife_default_t/idle_default_t.vnmclip_c",
                "animation/anims/viewmodel/knife/knife_default_t/idle_default_t.vnmclip_c",
                null),
        };

    public ResolvedWeaponAppearance Resolve(ViewmodelSpec viewmodel)
    {
        var key = viewmodel.Item.Trim();
        if (!key.StartsWith("weapon_", StringComparison.OrdinalIgnoreCase))
        {
            key = "weapon_" + key;
        }

        if (key.Equals("weapon_knife", StringComparison.OrdinalIgnoreCase) && viewmodel.Team == TeamSide.T)
        {
            key = "weapon_knife_t";
        }

        var modelPath = WeaponModelMap.TryGetValue(key, out var mapped)
            ? mapped
            : throw new NotSupportedException($"Unknown default weapon item '{viewmodel.Item}'.");

        var armsPath = viewmodel.Team == TeamSide.Ct
            ? "agents/models/ctm_sas/ctm_sas.vmdl_c"
            : "agents/models/tm_professional/tm_professional_varf3.vmdl_c";

        var animClip = ResolveAnimationClip(key, viewmodel);

        return new ResolvedWeaponAppearance
        {
            WeaponModelPath = modelPath,
            ArmsModelPath = armsPath,
            AnimationClipPath = animClip,
            MaterialOverridePath = null,
            WearFloat = viewmodel.Appearance?.WearFloat,
            PatternSeed = viewmodel.Appearance?.PatternSeed
        };
    }

    private static string ResolveAnimationClip(string key, ViewmodelSpec vm)
    {
        if (AnimMap.TryGetValue(key, out var entry))
        {
            return vm.State switch
            {
                ViewmodelActionState.Draw => entry.Draw,
                ViewmodelActionState.Inspect => entry.Inspect,
                ViewmodelActionState.PullPin => entry.PullPin ?? entry.Idle,
                _ => entry.Idle
            };
        }

        var isPistol = key is "weapon_deagle" or "weapon_usp_silencer" or "weapon_hkp2000"
            or "weapon_glock" or "weapon_p250" or "weapon_fiveseven" or "weapon_tec9"
            or "weapon_cz75a" or "weapon_revolver" or "weapon_elite";
        var prefix = isPistol
            ? "animation/anims/viewmodel/pistol/_default_pistol/"
            : "animation/anims/viewmodel/rifle/_default_rifle/";
        var suffix = isPistol ? "_pistol.vnmclip_c" : "_rifle.vnmclip_c";

        return vm.State switch
        {
            ViewmodelActionState.Draw => $"{prefix}draw{suffix}",
            ViewmodelActionState.Inspect => $"{prefix}lookat01{suffix}",
            _ => $"{prefix}idle{suffix}"
        };
    }

    public static IReadOnlyCollection<string> SupportedItems => WeaponModelMap.Keys;
}
