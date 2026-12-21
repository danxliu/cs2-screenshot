using System.Numerics;
using Cs2Shot.Renderer.Scene;
using Xunit;

namespace Cs2Shot.Tests;

public sealed class WorldAnimationClipTests
{
    [Theory]
    [InlineData("weapon_knife", false, "animation/anims/world/knife/_default_knife/idle_knife.vnmclip")]
    [InlineData("weapon_knife", true, "animation/anims/world/knife/_default_knife/idle_crouch_knife.vnmclip")]
    [InlineData("weapon_bayonet", false, "animation/anims/world/knife/_default_knife/idle_knife.vnmclip")]
    [InlineData("weapon_glock", false, "animation/anims/world/pistol/_default_pistol/idle_pistol.vnmclip")]
    [InlineData("weapon_glock", true, "animation/anims/world/pistol/_default_pistol/idle_crouch_pistol.vnmclip")]
    [InlineData("weapon_hegrenade", false, "animation/anims/world/grenade/_default_grenade/idle_grenade.vnmclip")]
    [InlineData("weapon_hegrenade", true, "animation/anims/world/grenade/_default_grenade/idle_crouch_grenade.vnmclip")]
    [InlineData("weapon_ak47", false, "animation/anims/world/rifle/_default_rifle/idle_rifle.vnmclip")]
    [InlineData("weapon_ak47", true, "animation/anims/world/rifle/_default_rifle/idle_crouch_rifle.vnmclip")]
    public void StationaryStandingAndCrouchingSelectsIdleClip(
        string activeWeapon,
        bool isCrouching,
        string expected)
    {
        var clip = HeadlessRenderSession.ResolveWorldAnimationClipPath(activeWeapon, isCrouching);

        Assert.Equal(expected, clip);
    }

    [Theory]
    [InlineData("weapon_knife", false, "animation/anims/world/knife/_default_knife/inair_stand_knife.vnmclip")]
    [InlineData("weapon_knife", true, "animation/anims/world/knife/_default_knife/inair_crouch_stand_knife.vnmclip")]
    [InlineData("weapon_usp_silencer", false, "animation/anims/world/pistol/_default_pistol/inair_stand_pistol.vnmclip")]
    [InlineData("weapon_usp_silencer", true, "animation/anims/world/pistol/_default_pistol/inair_crouch_stand_pistol.vnmclip")]
    [InlineData("weapon_ak47", false, "animation/anims/world/rifle/_default_rifle/inair_stand_rifle.vnmclip")]
    [InlineData("weapon_ak47", true, "animation/anims/world/rifle/_default_rifle/inair_crouch_stand_rifle.vnmclip")]
    [InlineData("weapon_flashbang", false, "animation/anims/world/grenade/_default_grenade/idle_grenade.vnmclip")]
    [InlineData("weapon_flashbang", true, "animation/anims/world/grenade/_default_grenade/idle_crouch_grenade.vnmclip")]
    public void AirborneStandingAndCrouchingSelectsInAirClip(
        string activeWeapon,
        bool isCrouching,
        string expected)
    {
        var clip = HeadlessRenderSession.ResolveWorldAnimationClipPath(
            activeWeapon,
            isCrouching,
            isOnGround: false,
            velocity: new Vector3(0f, 0f, 150f),
            yawDegrees: 0f);

        Assert.Equal(expected, clip);
    }

    [Theory]
    [InlineData(200f, 0f, 0f, false, "animation/anims/world/rifle/_default_rifle/run_n_rifle.vnmclip")]
    [InlineData(-200f, 0f, 0f, false, "animation/anims/world/rifle/_default_rifle/run_s_rifle.vnmclip")]
    [InlineData(0f, 200f, 0f, false, "animation/anims/world/rifle/_default_rifle/run_w_rifle.vnmclip")]
    [InlineData(0f, -200f, 0f, false, "animation/anims/world/rifle/_default_rifle/run_e_rifle.vnmclip")]
    [InlineData(0f, 200f, 90f, false, "animation/anims/world/rifle/_default_rifle/run_n_rifle.vnmclip")]
    [InlineData(200f, 0f, 90f, false, "animation/anims/world/rifle/_default_rifle/run_e_rifle.vnmclip")]
    [InlineData(100f, 0f, 0f, false, "animation/anims/world/rifle/_default_rifle/walk_n_rifle.vnmclip")]
    [InlineData(80f, 0f, 0f, true, "animation/anims/world/rifle/_default_rifle/crouch_n_rifle.vnmclip")]
    [InlineData(0f, -80f, 0f, true, "animation/anims/world/rifle/_default_rifle/crouch_e_rifle.vnmclip")]
    public void GroundedMovementMapsVelocityRelativeToYaw(
        float vx,
        float vy,
        float yawDegrees,
        bool isCrouching,
        string expected)
    {
        var clip = HeadlessRenderSession.ResolveWorldAnimationClipPath(
            "weapon_ak47",
            isCrouching,
            isOnGround: true,
            velocity: new Vector3(vx, vy, 0f),
            yawDegrees: yawDegrees);

        Assert.Equal(expected, clip);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("none")]
    [InlineData("NONE")]
    public void NoneOrNullWeaponReturnsNull(string? activeWeapon)
    {
        Assert.Null(HeadlessRenderSession.ResolveWorldAnimationClipPath(activeWeapon, isCrouching: false));
        Assert.Null(HeadlessRenderSession.ResolveWorldAnimationClipPath(activeWeapon, isCrouching: true, isOnGround: false));
    }
}
