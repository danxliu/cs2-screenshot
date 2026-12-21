using Cs2Shot.Core.Abstractions;
using Cs2Shot.Core.Models;
using Xunit;

namespace Cs2Shot.Tests;

public sealed class PistolViewmodelTests
{
    [Theory]
    [InlineData("weapon_hkp2000", "weapon_pist_hkp2000")]
    [InlineData("weapon_usp_silencer", "weapon_pist_usp_silencer")]
    public void FallbackPistolAnimationsUsePistolPose(string item, string modelFragment)
    {
        var appearance = new DefaultWeaponAppearanceProvider().Resolve(new ViewmodelSpec { Item = item });

        Assert.Contains(modelFragment, appearance.WeaponModelPath);
        Assert.EndsWith("animation/anims/viewmodel/pistol/_default_pistol/idle_pistol.vnmclip_c", appearance.AnimationClipPath);
    }
}
