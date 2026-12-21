using System.Numerics;
using Cs2Shot.Core.Abstractions;
using Cs2Shot.Core.Assets;
using Cs2Shot.Core.Crosshair;
using Cs2Shot.Core.Math;
using Cs2Shot.Core.Models;
using Cs2Shot.Overlay;
using Cs2Shot.Parity;
using SkiaSharp;
using Xunit;

namespace Cs2Shot.Tests;

public sealed class Source2CameraMathTests
{
    [Fact]
    public void DefaultVerticalFov_MatchesCs2Reference4By3()
    {
        var vFov = Source2CameraMath.HorizontalFovAt4By3ToVertical(90.0f);
        Assert.InRange(vFov, 73.73f, 73.75f);

        var hFov16By9 = Source2CameraMath.VerticalToHorizontalFov(vFov, 16.0f / 9.0f);
        Assert.InRange(hFov16By9, 106.25f, 106.27f);
    }

    [Fact]
    public void EyePosition_RespectsStanceAndDuckLerp()
    {
        var feet = new Vector3(100, 200, 300);

        var stand = Source2CameraMath.ComputeEyePosition(new CameraSpec
        {
            Position = feet, Origin = PositionOrigin.Feet, Stance = PlayerStance.Standing
        });
        Assert.Equal(364.0f, stand.Z, 3);

        var crouch = Source2CameraMath.ComputeEyePosition(new CameraSpec
        {
            Position = feet, Origin = PositionOrigin.Feet, Stance = PlayerStance.Crouching
        });
        Assert.Equal(346.0f, crouch.Z, 3);

        var halfDuck = Source2CameraMath.ComputeEyePosition(new CameraSpec
        {
            Position = feet, Origin = PositionOrigin.Feet, DuckAmount = 0.5f
        });
        Assert.Equal(355.0f, halfDuck.Z, 3);

        var eye = Source2CameraMath.ComputeEyePosition(new CameraSpec
        {
            Position = feet, Origin = PositionOrigin.Eye
        });
        Assert.Equal(feet, eye);
    }

    [Fact]
    public void AngleVectors_MatchSource2RightHandedZUp()
    {
        var (fwd0, right0, up0) = Source2CameraMath.AngleVectors(0, 0, 0);
        Assert.True(Vector3.Distance(fwd0, Vector3.UnitX) < 1e-4f);
        Assert.True(Vector3.Distance(right0, -Vector3.UnitY) < 1e-4f);
        Assert.True(Vector3.Distance(up0, Vector3.UnitZ) < 1e-4f);

        var (fwdDown, _, _) = Source2CameraMath.AngleVectors(90, 0, 0);
        Assert.True(Vector3.Distance(fwdDown, -Vector3.UnitZ) < 1e-4f);

        var (fwdLeft, _, _) = Source2CameraMath.AngleVectors(0, 90, 0);
        Assert.True(Vector3.Distance(fwdLeft, Vector3.UnitY) < 1e-4f);
    }

    [Fact]
    public void TryParseSetPosCommand_ParsesExactCoordinatesAndAngles()
    {
        var ok = Source2CameraMath.TryParseSetPosCommand(
            "setpos_exact -1168.25 -904.5 64.0; setang_exact -18.4 42.1 0.0",
            out var pos, out var pitch, out var yaw, out var roll, out var isExact);

        Assert.True(ok);
        Assert.True(isExact);
        Assert.Equal(-1168.25f, pos.X, 3);
        Assert.Equal(-904.5f, pos.Y, 3);
        Assert.Equal(64.0f, pos.Z, 3);
        Assert.Equal(-18.4f, pitch, 3);
        Assert.Equal(42.1f, yaw, 3);
        Assert.Equal(0.0f, roll, 3);
    }
}

public sealed class CrosshairTests
{
    [Fact]
    public void ShareCode_RoundTripsAllFields()
    {
        var input = new CrosshairConfig
        {
            Style = CrosshairStyle.ClassicStatic,
            Size = 2.5f,
            Thickness = 1.0f,
            Gap = -3.0f,
            DrawOutline = true,
            OutlineThickness = 1.0f,
            Dot = true,
            TStyle = false,
            ColorIndex = 5,
            ColorR = 255,
            ColorG = 120,
            ColorB = 40,
            Alpha = 220,
            UseAlpha = true,
            FollowRecoil = true,
            ReferenceScreenHeight = 1440,
            SniperWidth = 2
        };

        var code = CrosshairShareCode.Encode(input);
        Assert.StartsWith("CS", code);
        Assert.Equal(46, code.Length);

        var decoded = CrosshairShareCode.Decode(code);
        Assert.Equal(input.Style, decoded.Style);
        Assert.Equal(input.Size, decoded.Size, 1);
        Assert.Equal(input.Thickness, decoded.Thickness, 1);
        Assert.Equal(input.Gap, decoded.Gap, 1);
        Assert.Equal(input.DrawOutline, decoded.DrawOutline);
        Assert.Equal(input.Dot, decoded.Dot);
        Assert.Equal(input.ColorIndex, decoded.ColorIndex);
        Assert.Equal(input.ColorR, decoded.ColorR);
        Assert.Equal(input.ColorG, decoded.ColorG);
        Assert.Equal(input.ColorB, decoded.ColorB);
        Assert.Equal(input.Alpha, decoded.Alpha);
        Assert.Equal(input.FollowRecoil, decoded.FollowRecoil);
        Assert.Equal(input.ReferenceScreenHeight, decoded.ReferenceScreenHeight);
        Assert.Equal(input.SniperWidth, decoded.SniperWidth);
    }

    [Fact]
    public void ShareCode_RejectsLegacyFormat()
    {
        Assert.Throws<FormatException>(() => CrosshairShareCode.Decode("CSGO-zpstH-jozpK-AxiWq-GNC2a-pVnMC"));
    }

    [Fact]
    public void ShareCode_RejectsBase57Overflow()
    {
        Assert.Throws<FormatException>(() => CrosshairShareCode.Decode($"CS{new string('9', 44)}"));
    }

    [Fact]
    public void ShareCode_RejectsTamperedChecksum()
    {
        var code = CrosshairShareCode.Encode(new CrosshairConfig());
        var chars = code.ToCharArray();
        chars[2] = chars[2] == 'A' ? 'B' : 'A';
        var tampered = new string(chars);

        Assert.Throws<FormatException>(() => CrosshairShareCode.Decode(tampered));
    }

    [Fact]
    public void CrosshairRenderer_DrawsGrenadeLineupReticleWithoutGapOrOutline()
    {
        using var bmp = new SKBitmap(640, 360, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        bmp.Erase(SKColors.White);

        using (var canvas = new SKCanvas(bmp))
        {
            CrosshairRenderer.Draw(
                canvas,
                640,
                360,
                new CrosshairSpec
                {
                    Config = new CrosshairConfig
                    {
                        ColorIndex = 5, ColorR = 0, ColorG = 255, ColorB = 0,
                        Size = 2, Thickness = 2, DrawOutline = true, OutlineThickness = 1
                    },
                    GrenadeReticle = GrenadeReticleMode.Auto,
                    KeepUserCrosshair = false,
                    ShowGrenadeTickLabels = true
                },
                new ViewmodelSpec { Item = "weapon_smokegrenade" });
        }

        // Continuous cross lines must pass straight through the center with NO gap
        Assert.True(bmp.GetPixel(320, 180).Green > 200 && bmp.GetPixel(320, 180).Red < 100);
        Assert.True(bmp.GetPixel(10, 180).Green > 200 && bmp.GetPixel(10, 180).Red < 100);
        Assert.True(bmp.GetPixel(630, 180).Green > 200 && bmp.GetPixel(630, 180).Red < 100);
        Assert.True(bmp.GetPixel(320, 10).Green > 200 && bmp.GetPixel(320, 10).Red < 100);
        Assert.True(bmp.GetPixel(320, 350).Green > 200 && bmp.GetPixel(320, 350).Red < 100);

        // No black outline adjacent to the horizontal line (far from ticks)
        Assert.True(bmp.GetPixel(10, 178).Red > 200);
        Assert.True(bmp.GetPixel(10, 182).Red > 200);
    }

    [Fact]
    public void CrosshairRenderer_DrawsSniperScopeWhenZoomed()
    {
        using var bmp = new SKBitmap(640, 360, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        bmp.Erase(SKColors.White);

        using (var canvas = new SKCanvas(bmp))
        {
            CrosshairRenderer.Draw(
                canvas,
                640,
                360,
                new CrosshairSpec(),
                new ViewmodelSpec { Item = "weapon_awp", ZoomLevel = 1 });
        }

        // Corner should be masked black, center line dark, inside open aperture white
        Assert.Equal(0, bmp.GetPixel(5, 5).Red);
        Assert.Equal(255, bmp.GetPixel(350, 210).Red);
        Assert.Equal(0, bmp.GetPixel(320, 180).Red);
    }

    [Theory]
    [InlineData(1.0f)]
    [InlineData(2.0f)]
    [InlineData(3.0f)]
    public void CrosshairRenderer_IsPerfectlySymmetricForOddAndEvenThickness(float thickness)
    {
        const int w = 1280;
        const int h = 720;
        using var bmp = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        bmp.Erase(SKColors.White);

        using (var canvas = new SKCanvas(bmp))
        {
            CrosshairRenderer.Draw(
                canvas,
                w,
                h,
                new CrosshairSpec
                {
                    Config = new CrosshairConfig
                    {
                        ColorIndex = 5,
                        ColorR = 0,
                        ColorG = 255,
                        ColorB = 0,
                        Size = 2.0f,
                        Thickness = thickness,
                        Gap = -2.0f,
                        ReferenceScreenHeight = 720,
                        DrawOutline = true,
                        OutlineThickness = 1.0f
                    },
                    GrenadeReticle = GrenadeReticleMode.Off
                },
                new ViewmodelSpec { Item = "weapon_ak47" });
        }

        var t = Math.Max(1, (int)MathF.Round(thickness));
        var x0 = (w / 2) - (t / 2);
        var x1 = x0 + t - 1;
        var y0 = (h / 2) - (t / 2);
        var y1 = y0 + t - 1;

        static bool IsGreen(SKColor c) => c.Green > 200 && c.Red < 50 && c.Blue < 50;

        // Measure distance from center box edges to the first green pixel in all 4 directions
        int leftDist = 0, rightDist = 0, topDist = 0, bottomDist = 0;
        for (int d = 1; d < 20; d++)
        {
            if (leftDist == 0 && IsGreen(bmp.GetPixel(x0 - d, y0))) leftDist = d;
            if (rightDist == 0 && IsGreen(bmp.GetPixel(x1 + d, y0))) rightDist = d;
            if (topDist == 0 && IsGreen(bmp.GetPixel(x0, y0 - d))) topDist = d;
            if (bottomDist == 0 && IsGreen(bmp.GetPixel(x0, y1 + d))) bottomDist = d;
        }

        Assert.True(leftDist > 0);
        Assert.Equal(leftDist, rightDist);
        Assert.Equal(leftDist, topDist);
        Assert.Equal(leftDist, bottomDist);

        // Measure green bar lengths in all 4 directions
        int leftLen = 0, rightLen = 0, topLen = 0, bottomLen = 0;
        for (int d = leftDist; d < 30; d++)
        {
            if (IsGreen(bmp.GetPixel(x0 - d, y0))) leftLen++;
            if (IsGreen(bmp.GetPixel(x1 + d, y0))) rightLen++;
            if (IsGreen(bmp.GetPixel(x0, y0 - d))) topLen++;
            if (IsGreen(bmp.GetPixel(x0, y1 + d))) bottomLen++;
        }

        Assert.Equal(leftLen, rightLen);
        Assert.Equal(leftLen, topLen);
        Assert.Equal(leftLen, bottomLen);
    }
}

public sealed class AppearanceAndDiffTests
{
    [Fact]
    public void DefaultWeaponAppearanceProvider_ResolvesTeamSpecificKnifeAndC4()
    {
        var provider = new DefaultWeaponAppearanceProvider();
        var ctKnife = provider.Resolve(new ViewmodelSpec { Item = "weapon_knife", Team = TeamSide.Ct });
        var tKnife = provider.Resolve(new ViewmodelSpec { Item = "weapon_knife", Team = TeamSide.T });
        var c4 = provider.Resolve(new ViewmodelSpec { Item = "weapon_c4" });

        Assert.Contains("default_ct", ctKnife.WeaponModelPath);
        Assert.Contains("default_t", tKnife.WeaponModelPath);
        Assert.Equal("weapons/models/c4/weapon_c4.vmdl_c", c4.WeaponModelPath);
    }

    [Fact]
    public void ImageDiff_IdenticalIsPerfect_DifferentLowersSsim()
    {
        using var a = new SKBitmap(64, 64, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var b = new SKBitmap(64, 64, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        a.Erase(new SKColor(120, 150, 180));
        b.Erase(new SKColor(120, 150, 180));

        var same = ImageDiff.Compare(a, b);
        Assert.Equal(0.0, same.Mae, 6);
        Assert.Equal(1.0, same.Ssim, 6);
        Assert.True(double.IsPositiveInfinity(same.PsnrDb));

        b.Erase(new SKColor(20, 30, 40));
        var diff = ImageDiff.Compare(a, b);
        Assert.True(diff.Mae > 50.0);
        Assert.True(diff.Ssim < 0.8);
    }
}
