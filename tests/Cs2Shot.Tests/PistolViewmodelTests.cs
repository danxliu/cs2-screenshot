using Cs2Shot.Core.Abstractions;
using Cs2Shot.Core.Models;
using Xunit;

namespace Cs2Shot.Tests;

public sealed class PistolViewmodelTests
{
    [Theory]
    [InlineData("weapon_hkp2000", "weapon_pist_hkp2000", "animation/anims/viewmodel/pistol/pistol_hkp2000/idle_hkp.vnmclip_c")]
    [InlineData("weapon_cz75a", "weapon_pist_cz75a", "animation/anims/viewmodel/pistol/pistol_cz75a/idle_cz75a.vnmclip_c")]
    [InlineData("weapon_elite", "weapon_pist_elite", "animation/anims/viewmodel/pistol/pistol_elite/idle_elite.vnmclip_c")]
    [InlineData("weapon_revolver", "weapon_pist_revolver", "animation/anims/viewmodel/pistol/pistol_revolver/idle_revolver.vnmclip_c")]
    [InlineData("weapon_taser", "weapon_pist_taser", "animation/anims/viewmodel/pistol/pistol_taser/idle_taser.vnmclip_c")]
    [InlineData("weapon_usp_silencer", "weapon_pist_usp_silencer", "animation/anims/viewmodel/pistol/_default_pistol/idle_pistol.vnmclip_c")]
    public void PistolAnimationsResolveExpectedClips(string item, string modelFragment, string expectedClipSuffix)
    {
        var appearance = new DefaultWeaponAppearanceProvider().Resolve(new ViewmodelSpec { Item = item });

        Assert.Contains(modelFragment, appearance.WeaponModelPath);
        Assert.EndsWith(expectedClipSuffix, appearance.AnimationClipPath);
    }

    [Fact]
    public void UspSilencerDrawUsesSilencedPistolClip()
    {
        var appearance = new DefaultWeaponAppearanceProvider().Resolve(new ViewmodelSpec
        {
            Item = "weapon_usp_silencer",
            State = ViewmodelActionState.Draw
        });

        Assert.EndsWith("animation/anims/viewmodel/pistol/_default_pistol/draw_silenced_pistol.vnmclip_c", appearance.AnimationClipPath);
    }
}
