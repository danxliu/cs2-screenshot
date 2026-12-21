using System.Numerics;
using System.Text.Json;
using Cs2Shot.Cli;
using Cs2Shot.Cli.Commands;
using Cs2Shot.Core.Assets;
using Cs2Shot.Core.Crosshair;
using Cs2Shot.Core.Math;
using Cs2Shot.Core.Models;
using Cs2Shot.Demo;
using Cs2Shot.Overlay;
using Cs2Shot.Parity;
using Cs2Shot.Renderer.Scene;
using SkiaSharp;
using Xunit;

namespace Cs2Shot.Tests;

public sealed class RegressionTests
{
    [Theory]
    [InlineData("weapon_awp", 1, 40)]
    [InlineData("weapon_awp", 2, 10)]
    [InlineData("AWP", 2, 10)]
    [InlineData("weapon_ssg08", 2, 15)]
    public void ProjectionUsesThisShotsFovAndClipPlanes(string item, int zoom, float expectedFov)
    {
        var camera = new ValveResourceFormat.Renderer.Camera();
        var vm = new ViewmodelSpec { Item = item, ZoomLevel = zoom };
        var pose = new CameraSpec();
        HeadlessRenderSession.ConfigureCamera(camera, pose, vm, 1280, 720);
        Assert.Equal(0.75f / MathF.Tan(float.DegreesToRadians(expectedFov / 2)), camera.ProjectionMatrix.M11, 3);
        HeadlessRenderSession.ConfigureCamera(camera, pose with { VerticalFov = 60 }, vm, 1280, 720);
        Assert.Equal(MathF.Sqrt(3), camera.ProjectionMatrix.M22, 4);
        HeadlessRenderSession.ConfigureCamera(camera, pose, new ViewmodelSpec(), 1280, 720);
        Assert.Equal(0.75f, camera.ProjectionMatrix.M11, 4);
        Assert.Equal(7f, camera.ProjectionMatrix.M43, 2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void SniperScopeHasSoftEdgesAndNoHipfireCrosshair(int zoom)
    {
        using var image = new SKBitmap(1280, 720);
        using var canvas = new SKCanvas(image);
        canvas.Clear(SKColors.White);
        var vm = new ViewmodelSpec { Item = "weapon_awp", ZoomLevel = zoom };
        CrosshairRenderer.Draw(canvas, 1280, 720, new CrosshairSpec(), vm);
        if (zoom == 0)
        {
            Assert.Equal(SKColors.White, image.GetPixel(642, 360));
            Assert.Equal(SKColors.White, image.GetPixel(10, 10));
            return;
        }
        Assert.Equal(SKColors.Black, image.GetPixel(640, 360));
        Assert.Equal(SKColors.White, image.GetPixel(660, 380));
        Assert.InRange(image.GetPixel(930, 380).Red, 75, 180);
        Assert.Equal(SKColors.Black, image.GetPixel(955, 380));
    }

    [Theory]
    [InlineData("setpos_exact", PlayerStance.Standing, 164)]
    [InlineData("setpos_exact", PlayerStance.Crouching, 146)]
    [InlineData("setpos", PlayerStance.Standing, 164)]
    public void PastedPositionUsesPlayerOrigin(string command, PlayerStance stance, int expectedZ)
    {
        var pose = RenderCommand.ResolvePose(new RenderSettings { SetPos = $"{command} 1 2 100; setang 0 90 0" });
        var eye = Source2CameraMath.ComputeEyePosition(new CameraSpec
        {
            Position = pose.Pos, Origin = pose.Origin, Stance = stance
        });
        Assert.Equal(new Vector3(1, 2, expectedZ), eye);
    }

    [Fact]
    public void ExplicitAssetsRequirePakOrExtractedBundle()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var maps = dir.CreateSubdirectory("maps");
            File.WriteAllBytes(Path.Combine(maps.FullName, "de_test.vpk"), []);
            var missing = Assert.Throws<FileNotFoundException>(() => Cs2AssetResolver.Resolve("de_test", dir.FullName));
            Assert.EndsWith("pak01_dir.vpk", missing.FileName);
            Assert.Null(Cs2AssetResolver.TryReadManifest(dir.FullName));
            var manifest = Path.Combine(dir.FullName, "bundle.json");
            File.WriteAllText(manifest, "{");
            Assert.Null(Cs2AssetResolver.TryReadManifest(dir.FullName));
            File.WriteAllText(manifest, """{"Maps":["de_test"]}""");
            Assert.Equal("de_test", Assert.Single(Cs2AssetResolver.TryReadManifest(dir.FullName)!.Maps));
            dir.CreateSubdirectory("shared");
            var source = Cs2AssetResolver.Resolve(" DE_TEST.VPK ", dir.FullName);
            Assert.True(source.IsBundle);
            Assert.Equal("de_test", source.MapName);
            var missingPath = Path.Combine(dir.FullName, "absent", "de_test.vpk");
            Assert.Equal(missingPath, Assert.Throws<FileNotFoundException>(() =>
                Cs2AssetResolver.Resolve(missingPath, dir.FullName)).FileName);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void HalfOutlineHasPartialCoverageAtTheEdge()
    {
        using var image = new SKBitmap(100, 100);
        using var canvas = new SKCanvas(image);
        byte Edge(float thickness)
        {
            canvas.Clear(SKColors.White);
            var config = new CrosshairConfig { Size = 0, Dot = true, OutlineThickness = thickness };
            CrosshairRenderer.Draw(canvas, 100, 100, new CrosshairSpec
            {
                ShareCode = CrosshairShareCode.Encode(config)
            }, new ViewmodelSpec());
            return image.GetPixel(49, 50).Red;
        }
        Assert.Equal(0, Edge(1f));
        Assert.InRange(Edge(0.5f), 120, 135);
    }

    [Fact]
    public void DiffUsesGaussianLocalStatisticsAndHandlesTinyImages()
    {
        using var a = new SKBitmap(11, 11);
        using var b = new SKBitmap(11, 11);
        a.Erase(SKColors.Black);
        b.Erase(SKColors.Black);
        b.SetPixel(5, 5, SKColors.White);
        var center = ImageDiff.Compare(a, b);
        b.Erase(SKColors.Black);
        b.SetPixel(0, 0, SKColors.White);
        var corner = ImageDiff.Compare(a, b);
        Assert.Equal(center.Rmse, corner.Rmse);
        Assert.True(center.Ssim < 0.01 && corner.Ssim > 0.99);

        using var tiny = new SKBitmap(1, 1);
        tiny.Erase(SKColors.White);
        var same = ImageDiff.Compare(tiny, tiny);
        Assert.Equal(1, same.Ssim);
        var json = JsonSerializer.Serialize(same);
        Assert.True(double.IsPositiveInfinity(JsonSerializer.Deserialize<ImageDiffMetrics>(json)!.PsnrDb));
    }

    private static readonly RenderStateSnapshot Recorded = new()
    {
        MapName = "de_mirage", PlayerName = "Focal", Tick = 99, Health = 65,
        Camera = new CameraSpec { Position = Vector3.UnitY, Origin = PositionOrigin.Eye },
        Viewmodel = new ViewmodelSpec { Item = "weapon_awp", Team = TeamSide.Ct, LeftHand = true, Fov = 67, ZoomLevel = 2 }
    };

    private sealed class Demo : IDemoStateProvider
    {
        public Task<DemoSummary> InspectAsync(string path, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<RenderStateSnapshot> ExtractSnapshotAsync(DemoSelector selector, CancellationToken ct = default)
        {
            Assert.Equal("match.dem", selector.Path);
            Assert.Equal("0", selector.Player);
            return Task.FromResult(Recorded);
        }
    }

    [Fact]
    public void DemoCliOptionsWorkWithoutItemOverride()
    {
        var vm = RenderCommand.ResolveViewmodel(new RenderSettings
        {
            ViewmodelOffset = "0 -1 2", Zoom = 0, Team = "t", ViewmodelState = "inspect", ViewmodelFov = 65
        }, Recorded.Viewmodel);
        Assert.Equal(Recorded.Viewmodel with
        {
            OffsetX = 0, OffsetY = -1, OffsetZ = 2, ZoomLevel = 0, Team = TeamSide.T,
            State = ViewmodelActionState.Inspect, Fov = 65
        }, vm);
        Assert.Equal(Recorded.Viewmodel, RenderCommand.ResolveViewmodel(new RenderSettings(), Recorded.Viewmodel));
        Assert.False(RenderCommand.ResolveViewmodel(new RenderSettings { RightHand = true }, Recorded.Viewmodel).LeftHand);
    }

    [Fact]
    public async Task BatchUsesDemoMapAndPreservesOmittedFields()
    {
        const string input = """
            {"demo":{"path":"match.dem","player":"0"},"viewmodel":{"leftHand":false,"zoomLevel":0,"offsetY":0},
             "output":{"path":"out.png","debugWatermark":true}}
            """;
        var (request, snapshot) = await BatchCommand.PrepareAsync(input, new Demo(), default);
        Assert.True(request.Output.DebugWatermark);
        Assert.Equal(Recorded with
        {
            Viewmodel = Recorded.Viewmodel with { LeftHand = false, ZoomLevel = 0, OffsetY = 0 }
        }, snapshot);
    }

    [Fact]
    public void WatermarkIsOptInAndBuildMetadataIsAlwaysInSidecars()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "shot.png");
            var frame = new RenderedFrame
            {
                Width = 640, Height = 360, RgbaPixels = new byte[640 * 360 * 4], BottomUp = false,
                RenderTimeMs = 0, MapLoadTimeMs = 0, GlRenderer = "", GlVersion = ""
            };
            foreach (var on in new[] { false, true })
            {
                RenderCommand.SaveComposited(frame, Recorded, new CrosshairSpec(),
                    new LayerToggles { ShowCrosshair = false }, path, OutputFormat.Png, 92, true, on);
                using var image = SKBitmap.Decode(path);
                Assert.Equal(on, image.GetPixel(630, 10).Alpha > 0);
                Assert.Equal(0, image.GetPixel(10, 10).Alpha);
                using var meta = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(path, ".json")));
                Assert.Equal(BuildInfo.Commit, meta.RootElement.GetProperty("buildCommit").GetString());
                Assert.Equal(on, meta.RootElement.GetProperty("debugWatermark").GetBoolean());
            }
        }
        finally { dir.Delete(true); }
    }
}
