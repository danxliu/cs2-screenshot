using System.Diagnostics;
using System.Numerics;
using Cs2Shot.Core.Abstractions;
using Cs2Shot.Core.Assets;
using Cs2Shot.Core.Math;
using Cs2Shot.Core.Models;
using Cs2Shot.Renderer.Context;
using Microsoft.Extensions.Logging;
using OpenTK.Graphics.OpenGL;
using ValvePak;
using ValveResourceFormat;
using ValveResourceFormat.CompiledShader;
using ValveResourceFormat.IO;
using ValveResourceFormat.Renderer;
using ValveResourceFormat.Renderer.Buffers;
using ValveResourceFormat.Renderer.Entities;
using ValveResourceFormat.Renderer.Materials;
using ValveResourceFormat.Renderer.SceneNodes;
using ValveResourceFormat.Renderer.World;
using ValveResourceFormat.ResourceTypes;
using ValveResourceFormat.ResourceTypes.ModelAnimation;
using ValveResourceFormat.Serialization.KeyValues;
using VrfRenderer = ValveResourceFormat.Renderer.Renderer;

namespace Cs2Shot.Renderer.Scene;

public sealed record SkyboxDiagnostics(
    string? Resource, bool PrefabLoaded, bool CameraResolved, bool VolumeActive,
    int SceneCount, bool PassSelected);

public sealed record RenderedFrame
{
    public required byte[] RgbaPixels { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required bool BottomUp { get; init; }
    public required double RenderTimeMs { get; init; }
    public required double MapLoadTimeMs { get; init; }
    public required string GlRenderer { get; init; }
    public required string GlVersion { get; init; }
    public string? ActiveViewmodelPath { get; init; }
    public SkyboxDiagnostics? Skybox { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>
/// Manages a headless OpenGL context and caches the currently loaded map scene in VRAM
/// so batch renders on the same map execute in milliseconds instead of reloading assets.
/// </summary>
public sealed class HeadlessRenderSession : IDisposable
{
    private readonly IGlContext _gl;
    private readonly IWeaponAppearanceProvider _appearanceProvider;
    private readonly IWorldPlayerAppearanceProvider _worldAppearanceProvider;
    private GraphicsDevice? _graphicsDevice;
    private GraphicsContext? _graphicsContext;
    private Package? _mapPackage;
    private Package? _pakPackage;
    private readonly List<Package> _extraPackages = [];
    private GameFileLoader? _fileLoader;
    private RendererContext? _rendererContext;
    private VrfRenderer? _renderer;
    private ValveResourceFormat.Renderer.Scene? _scene;
    private EntitySystem? _entitySystem;
    private Framebuffer? _mainFramebuffer;
    private Framebuffer? _outputFramebuffer;
    private TextRenderer? _textRenderer;
    private ModelSceneNode? _vmArmsNode;
    private ModelSceneNode? _vmWeaponNode;
    private WorldPlayerScene? _worldPlayers;
    private UtilityScene? _utilityScene;
    private UtilityEffectPass? _utilityEffectPass;
    private DynamicObjectScene? _dynamicObjects;
    private readonly Dictionary<(int Buffer, nint Start, int Count, int Size), int> _mirroredIndices = [];
    private string? _loadedVmKey;
    private string? _loadedKey;
    private double _lastMapLoadMs;
    private bool _disposed;
    private readonly ILogger _logger;

    public string GlRenderer => _gl.RendererName;
    public string GlVersion => _gl.GlVersion;
    public System.Numerics.Matrix4x4? LastSpawnCameraMatrix { get; private set; }
    public int LoadedNodeCount { get; private set; }
    public int LoadedSceneCount { get; private set; }

    public HeadlessRenderSession(IWeaponAppearanceProvider? appearanceProvider = null, ILogger? logger = null)
    {
        _gl = GlContextFactory.CreateHeadless();
        _appearanceProvider = appearanceProvider ?? new DefaultWeaponAppearanceProvider();
        _worldAppearanceProvider = new DefaultWorldPlayerAppearanceProvider();
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        _graphicsDevice = GraphicsDevice.Create();
        _graphicsContext = _graphicsDevice.CreateContext();
        _graphicsContext.Begin();

        // VRF expects the host to set up the OpenGL environment on the current context. Without
        // SetDefaultRenderState, vertex attributes that a mesh has no stream for keep the GL default
        // (0, 0, 0, 1) instead of zero, which makes csgo_environment materials that read vCOLOR.a as a
        // vertex-paint mask multiply their albedo to black.
        GLEnvironment.Initialize(_logger);
        GLEnvironment.SetDefaultRenderState();
    }

    public void EnsureMapLoaded(ResolvedAssetSource source)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _gl.MakeCurrent();

        var key = $"{source.RootDirectory}|{source.MapVpkPath}";
        if (string.Equals(_loadedKey, key, StringComparison.OrdinalIgnoreCase) && _renderer is not null)
        {
            _lastMapLoadMs = 0;
            return;
        }

        DisposeLoadedScene();

        var sw = Stopwatch.StartNew();

        _mapPackage = new Package();
        _mapPackage.Read(source.MapVpkPath);

        _fileLoader = new GameFileLoader(_mapPackage, source.MapVpkPath, _logger);

        if (source.IsBundle)
        {
            if (File.Exists(source.Pak01DirVpkPath))
            {
                _pakPackage = new Package();
                _pakPackage.Read(source.Pak01DirVpkPath);
                _fileLoader.AddPackageToSearch(_pakPackage);
            }
            else if (Directory.Exists(source.Pak01DirVpkPath))
            {
                _fileLoader.AddDiskPathToSearch(source.Pak01DirVpkPath);
            }

            // Mount bundled shader VPK archives (csgo + core)
            var sharedDir = Path.Combine(source.RootDirectory, "shared");
            foreach (var shaderPath in new[]
                     {
                         Path.Combine(sharedDir, "shaders_vulkan_dir.vpk"),
                         Path.Combine(sharedDir, "core", "shaders_vulkan_dir.vpk")
                     })
            {
                if (File.Exists(shaderPath))
                {
                    var pkg = new Package();
                    pkg.Read(shaderPath);
                    _extraPackages.Add(pkg);
                    _fileLoader.AddPackageToSearch(pkg);
                }
            }

            // VRF mounts each spawn group's VPK by its original maps/... path.
            _fileLoader.AddDiskPathToSearch(source.RootDirectory);
            var bundleInfo = Path.Combine(sharedDir, "gameinfo.gi");
            if (File.Exists(bundleInfo)) _fileLoader.FindAndLoadSearchPaths(bundleInfo);
        }
        else
        {
            if (File.Exists(source.Pak01DirVpkPath))
            {
                _pakPackage = new Package();
                _pakPackage.Read(source.Pak01DirVpkPath);
                _fileLoader.AddPackageToSearch(_pakPackage);
            }

            // Also honor CS2 gameinfo.gi search paths for core/platform/shaders
            var gameInfoDir = source.RootDirectory;
            if (File.Exists(Path.Combine(gameInfoDir, "gameinfo.gi")))
            {
                _fileLoader.FindAndLoadSearchPaths(Path.Combine(gameInfoDir, "gameinfo.gi"));
            }
        }

        _rendererContext = new RendererContext(_fileLoader, _logger);
        _rendererContext.TextureStreaming.Mode = ValveResourceFormat.Renderer.Materials.TextureStreamingMode.Immediate;
        _renderer = new VrfRenderer(_rendererContext);
        _renderer.Initialize();
        _renderer.LoadRendererResources();

        _scene = _renderer.Scene;
        _entitySystem = _renderer.EntitySystem;
        _worldPlayers = new WorldPlayerScene(_scene);
        _utilityScene = new UtilityScene(_scene);
        _utilityEffectPass = new UtilityEffectPass();
        _dynamicObjects = new DynamicObjectScene(_scene, _appearanceProvider);

        var mapPath = $"maps/{source.MapName}.vmap_c";
        var worldLoader = WorldLoader.LoadMap(mapPath, _scene, _entitySystem);
        LastSpawnCameraMatrix = worldLoader.SpawnCameraMatrix;

        // Remove debug/vis overlay nodes that shouldn't appear in player screenshots
        foreach (var vis in _scene.AllNodes.Where(n => n is VisibilitySceneNode or NavMeshSceneNode or NavSpaceSceneNode or CS2BombDamageSceneNode).ToList())
        {
            _scene.Remove(vis, false);
        }

        if (worldLoader.DefaultEnabledLayers.Count > 0)
        {
            _scene.SetLayersEnabled(worldLoader.DefaultEnabledLayers, true);
        }

        _scene.CreateBuffers();
        _scene.Initialize();
        _scene.UpdateBuffers();

        _textRenderer = new TextRenderer(_rendererContext, _renderer.Camera);
        _textRenderer.Load();

        // Ensure any secondary scenes (e.g., 3D skybox) added via entity system are initialized
        foreach (var s in _renderer.Scenes)
        {
            if (s != _scene)
            {
                s.CreateBuffers();
                s.Initialize();
                s.UpdateBuffers();
            }
        }

        LoadedNodeCount = _scene.AllNodes.Count();
        LoadedSceneCount = _renderer.Scenes.Count;

        sw.Stop();
        _lastMapLoadMs = sw.Elapsed.TotalMilliseconds;
        _loadedKey = key;
    }

    public RenderedFrame RenderFrame(RenderStateSnapshot snapshot, QualitySpec quality, LayerToggles layers, int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_renderer is null || _scene is null || _rendererContext is null)
        {
            throw new InvalidOperationException("No map is loaded. Call EnsureMapLoaded first.");
        }

        _gl.MakeCurrent();

        var warnings = new List<string>();
        var sw = Stopwatch.StartNew();

        // Configure renderer quality settings (keep VRF defaults for speed + fidelity)
        _renderer.Settings.StaticSunShadows = quality.EnableShadows;
        _renderer.Settings.FogEnabled = quality.EnableFog;
        _renderer.Settings.ShowSkybox = quality.EnableSkybox && Environment.GetEnvironmentVariable("CS2SHOT_NO_SKY") != "1";
        _renderer.Postprocess.Enabled = quality.EnablePostProcess;
        _renderer.Postprocess.ColorCorrectionEnabled = quality.EnablePostProcess;
        _renderer.Settings.EnableScreenSpaceAo = true;
        _renderer.Settings.VolumetricFogEnabled = quality.EnableFog;
        _renderer.ShadowTextureSize = quality.ShadowMapSize;

        var cam = _renderer.Camera;
        ConfigureCamera(cam, snapshot.Camera, snapshot.Viewmodel, width, height);
        // Both VRF cameras take horizontal degrees at 4:3. Keep the viewmodel independent of world zoom.
        _rendererContext.FieldOfView = 90.0f;
        _rendererContext.ViewmodelFieldOfView = Math.Clamp(snapshot.Viewmodel.Fov, 54.0f, 68.0f);

        // Optional CS2 first-person viewmodel pass (agent arms + any weapon/grenade/knife + animation clip)
        string? activeViewmodel = null;
        if (layers.ShowViewmodel && !snapshot.Viewmodel.IsScoped
            && !string.Equals(snapshot.Viewmodel.Item, "none", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var resolved = _appearanceProvider.Resolve(snapshot.Viewmodel);
                EnsureViewmodelNodes(resolved, snapshot.Viewmodel.LeftHand, warnings);
                UpdateViewmodelTransform(cam, snapshot.Viewmodel);
                if (_vmWeaponNode != null) activeViewmodel = resolved.WeaponModelPath;
            }
            catch (Exception ex)
            {
                RemoveViewmodelNodes();
                warnings.Add($"Viewmodel '{snapshot.Viewmodel.Item}' failed: {ex.Message}");
            }
        }
        else
        {
            RemoveViewmodelNodes();
        }

        if (layers.ShowPlayers)
        {
            SyncWorldPlayers(snapshot.OtherPlayers, warnings);
        }
        else
        {
            _worldPlayers?.RemoveMissing(new HashSet<int>());
        }

        if (layers.ShowUtility && snapshot.Utility is not null)
        {
            SyncUtility(snapshot.Utility, warnings);
            SyncDynamicObjects(snapshot.Utility, warnings);
        }
        else
        {
            _utilityScene?.RemoveMissing(new HashSet<uint>(), new HashSet<uint>());
            _dynamicObjects?.RemoveMissing(new HashSet<uint>());
        }

        // Prepare HDR+D32FS8 MainFramebuffer (exact format expected by VRF's Postprocess & Reverse-Z depth).
        // VRF's post-processing always resolves the scene through a sampler2DMS compute shader, so the
        // main framebuffer must be a multisample texture even when MSAA is disabled; 1 sample is the
        // non-multisampled path. Passing 0 would create a Texture2D that the resolve reads as black.
        var msaa = Math.Max(1, quality.MsaaSamples);
        if (_mainFramebuffer is null)
        {
            _mainFramebuffer = Framebuffer.Prepare(
                "MainFramebuffer",
                width,
                height,
                msaa,
                ImageFormat.RGBA16161616F,
                ImageFormat.D32FS8);
            _mainFramebuffer.Initialize();
            _renderer.MainFramebuffer = _mainFramebuffer;
            _renderer.Postprocess.Load(msaa);
        }
        else if (_mainFramebuffer.Width != width || _mainFramebuffer.Height != height || _mainFramebuffer.NumSamples != msaa)
        {
            var msaaChanged = _mainFramebuffer.NumSamples != msaa;
            _mainFramebuffer.Resize(width, height, msaa);
            if (msaaChanged)
            {
                _renderer.Postprocess.Load(msaa);
            }
        }

        // Prepare offscreen RGBA8 output framebuffer for post-process resolve + readback
        if (_outputFramebuffer is null || _outputFramebuffer.Width != width || _outputFramebuffer.Height != height)
        {
            _outputFramebuffer?.Delete();
            _outputFramebuffer = Framebuffer.Prepare(
                "cs2shot-output",
                width,
                height,
                0,
                ImageFormat.RGBA8888,
                null);
            _outputFramebuffer.Initialize();
        }

        var updateContext = new ValveResourceFormat.Renderer.Scene.UpdateContext
        {
            Camera = cam,
            TextRenderer = _textRenderer!,
            Timestep = 0.016f
        };

        var hiddenParticles = quality.EnableParticles ? [] : _renderer.Scenes
            .SelectMany(s => s.AllNodes).OfType<ParticleSceneNode>().Where(p => p.Visible).ToArray();
        try
        {
            foreach (var particle in hiddenParticles) particle.Visible = false;
            if (quality.EnableParticles) _utilityScene?.PlaceScorchMarks();
            _rendererContext.ShaderLoader.LinkLoadedShaders();
            if (DiagEnabled) LogWorldPlayerDiagnostics("before-update", snapshot.OtherPlayers);
            _renderer.Update(updateContext);
            if (quality.EnableParticles) _utilityScene?.Warmup(updateContext);
            if (DiagEnabled) LogWorldPlayerDiagnostics("after-update", snapshot.OtherPlayers);
            SyncViewmodelWeaponBone(updateContext);
            _scene.UpdateBuffers();

            // First render registers texture demand. Resolve the second after streaming settles.
            for (var pass = 0; pass < 2; pass++)
            {
                _renderer.Update(updateContext);
                SyncViewmodelWeaponBone(updateContext);
                _scene.UpdateBuffers();
                _renderer.Render(_mainFramebuffer);
                if (pass == 0) _rendererContext.TextureStreaming.FinishAllStreaming(CancellationToken.None);
            }
            if (quality.EnableParticles && _utilityScene != null && _utilityEffectPass != null)
            {
                _utilityEffectPass.UpdateSmokes(_utilityScene.ActiveSmokes);
                _utilityEffectPass.Render(_mainFramebuffer, cam);
            }
            _renderer.PostprocessRender(_mainFramebuffer, _outputFramebuffer, flipY: false);
        }
        finally
        {
            foreach (var particle in hiddenParticles) particle.Visible = true;
            _utilityScene?.ClearScorchMarks();
        }

        GL.Finish();

        // Read back pixels from resolved output framebuffer
        var pixels = new byte[width * height * 4];
        GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _outputFramebuffer.FboHandle);
        GL.ReadBuffer(ReadBufferMode.ColorAttachment0);
        GL.PixelStore(PixelStoreParameter.PackAlignment, 1);
        GL.ReadPixels(0, 0, width, height, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        var glErr = GL.GetError();
        if (glErr != ErrorCode.NoError)
        {
            warnings.Add($"GL error after ReadPixels: {glErr}");
        }
        GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, 0);

        sw.Stop();
        var skybox = DescribeSkybox(_renderer);
        if (_renderer.Settings.ShowSkybox && skybox.Resource != null && !skybox.PassSelected)
        {
            warnings.Add($"No 3D sky view for '{skybox.Resource}' (loaded={skybox.PrefabLoaded}, camera={skybox.CameraResolved}).");
        }

        return new RenderedFrame
        {
            RgbaPixels = pixels,
            Width = width,
            Height = height,
            BottomUp = true,
            RenderTimeMs = sw.Elapsed.TotalMilliseconds,
            MapLoadTimeMs = _lastMapLoadMs,
            GlRenderer = _gl.RendererName,
            GlVersion = _gl.GlVersion,
            ActiveViewmodelPath = activeViewmodel,
            Skybox = skybox,
            Warnings = warnings
        };
    }

    internal static void ConfigureCamera(Camera cam, CameraSpec pose, ViewmodelSpec vm, int width, int height)
    {
        var vertical = Source2CameraMath.EffectiveVerticalFov(pose, vm);
        cam.FieldOfView = Source2CameraMath.VerticalToHorizontalFov(vertical, 4f / 3f);
        cam.NearPlane = pose.NearPlane;
        cam.FarPlane = pose.FarPlane;
        // SetViewportSize builds the projection from the current FOV and clipping planes.
        cam.SetViewportSize(width, height);
        cam.SetLocation(Source2CameraMath.ComputeEyePosition(pose));
        cam.SetFromQAngle(new Vector3(pose.Pitch, pose.Yaw, pose.Roll));
        cam.RecalculateMatrices();
    }

    private static SkyboxDiagnostics DescribeSkybox(VrfRenderer renderer)
    {
        var entities = renderer.EntitySystem;
        var reference = entities.ActiveSkyboxReference;
        var target = reference?.SpawnData?.GetStringProperty("targetmapname");
        var name = string.IsNullOrWhiteSpace(target) ? null : WorldLoader.GetSpawnGroupMapName(target);
        var loaded = name != null && entities.SpawnGroupManager.Groups.Any(g =>
            g.HasOwnScene && g.MapName.Equals(name, StringComparison.OrdinalIgnoreCase) && renderer.Scenes.Contains(g.Scene));
        var camera = reference?.FindSkyCamera() != null;
        var volume = SkyCameraVolume.FindActive(
            entities.Entities.OfType<SkyCameraVolume>().ToArray(), renderer.Camera.Location) is { Target: not null };
        // Mirror VRF CollectViews. A selected pass may be completely occluded at this pose.
        var hasView = volume || (camera && reference?.SkyWorldGroup is { } group &&
            renderer.Scenes.Any(s => s.WorldGroup == group));
        return new SkyboxDiagnostics(name == null ? null : name + ".vmap_c", loaded, camera, volume,
            renderer.Scenes.Count, renderer.Settings.ShowSkybox && hasView);
    }

    private void SyncDynamicObjects(UtilitySnapshot? utility, List<string> warnings)
    {
        if (_dynamicObjects is null || utility is null)
        {
            return;
        }

        try
        {
            _dynamicObjects.Sync(utility);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            warnings.Add($"Dynamic world objects could not be fully rendered: {ex.Message}");
        }
    }

    private void SyncUtility(UtilitySnapshot? utility, List<string> warnings)
    {
        if (_utilityScene is null || utility is null)
        {
            return;
        }

        var smokeIds = new HashSet<uint>();
        foreach (var smoke in utility.Smokes)
        {
            smokeIds.Add(smoke.EntityId);
            try
            {
                _utilityScene.Upsert(smoke);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                warnings.Add($"Smoke proxy {smoke.EntityId} could not be rendered: {ex.Message}");
            }
        }

        var infernoIds = new HashSet<uint>();
        foreach (var inferno in utility.Infernos)
        {
            infernoIds.Add(inferno.EntityId);
            try
            {
                _utilityScene.Upsert(inferno);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                warnings.Add($"Inferno proxy {inferno.EntityId} could not be rendered: {ex.Message}");
            }
        }

        _utilityScene.RemoveMissing(smokeIds, infernoIds);
    }

    private void SyncWorldPlayers(IReadOnlyList<PlayerSnapshot> players, List<string> warnings)
    {
        if (_worldPlayers is null)
        {
            return;
        }

        var activeIds = new HashSet<int>();
        foreach (var player in players)
        {
            activeIds.Add(player.ControllerEntityId);
            var appearance = _worldAppearanceProvider.Resolve(player);
            warnings.AddRange(appearance.Warnings);

            string? weaponPath = null;
            if (!string.Equals(player.ActiveWeapon, "none", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    weaponPath = _appearanceProvider.Resolve(new ViewmodelSpec
                    {
                        Item = player.ActiveWeapon,
                        Team = player.Team
                    }).WeaponModelPath;
                }
                catch (NotSupportedException ex)
                {
                    warnings.Add($"World weapon '{player.ActiveWeapon}' for '{player.Name}' was not resolved: {ex.Message}");
                }
            }

            var yaw = player.BodyOrientation.Y * (MathF.PI / 180.0f);
            var transform = Matrix4x4.CreateFromAxisAngle(Vector3.UnitZ, yaw)
                            * Matrix4x4.CreateTranslation(player.Position);
            var isCrouching = player.DuckAmount >= 0.5f;
            var animationClipPath = ResolveWorldAnimationClipPath(
                player.ActiveWeapon,
                isCrouching,
                player.IsGrounded,
                player.Velocity,
                player.Yaw);
            try
            {
                _worldPlayers.Upsert(
                    player.ControllerEntityId,
                    appearance.CharacterModelPath,
                    transform,
                    weaponPath,
                    onWarning: warnings.Add,
                    animationClipPath: animationClipPath);
            }
            catch (Exception ex) when (ex is InvalidOperationException or FileNotFoundException)
            {
                warnings.Add($"World player '{player.Name}' could not be loaded: {ex.Message}");
                _worldPlayers.Remove(player.ControllerEntityId);
            }
        }

        _worldPlayers.RemoveMissing(activeIds);
    }

    private const float WorldMoveSpeedThreshold = 25.0f;
    private const float WorldRunSpeedThreshold = 150.0f;
    private const float WorldAirMoveSpeedThreshold = 100.0f;

    private static readonly string[] EightWayDirections = ["n", "ne", "e", "se", "s", "sw", "w", "nw"];
    private static readonly string[] FourWayDirections = ["n", "e", "s", "w"];

    internal static string? ResolveWorldAnimationClipPath(
        string? activeWeapon,
        bool isCrouching,
        bool isOnGround = true,
        Vector3 velocity = default,
        float yawDegrees = 0f)
    {
        var category = ResolveWorldAnimationCategory(activeWeapon);
        if (category is null)
        {
            return null;
        }

        var prefix = $"animation/anims/world/{category}/_default_{category}";
        var crouchPrefix = isCrouching ? "crouch_" : string.Empty;

        // Grenade category in pak01_dir.vpk only ships idle_grenade and idle_crouch_grenade.
        if (category == "grenade")
        {
            return $"{prefix}/idle_{crouchPrefix}grenade.vnmclip";
        }

        var horizontalSpeed = MathF.Sqrt(velocity.X * velocity.X + velocity.Y * velocity.Y);

        if (!isOnGround)
        {
            if (horizontalSpeed >= WorldAirMoveSpeedThreshold)
            {
                var dir4 = ResolveRelativeDirection(velocity, yawDegrees, FourWayDirections);
                return $"{prefix}/inair_{crouchPrefix}{dir4}_{category}.vnmclip";
            }

            return $"{prefix}/inair_{crouchPrefix}stand_{category}.vnmclip";
        }

        if (horizontalSpeed >= WorldMoveSpeedThreshold)
        {
            var dir8 = ResolveRelativeDirection(velocity, yawDegrees, EightWayDirections);
            if (isCrouching)
            {
                return $"{prefix}/crouch_{dir8}_{category}.vnmclip";
            }

            var movePrefix = horizontalSpeed >= WorldRunSpeedThreshold ? "run" : "walk";
            return $"{prefix}/{movePrefix}_{dir8}_{category}.vnmclip";
        }

        return $"{prefix}/idle_{crouchPrefix}{category}.vnmclip";
    }

    private static string? ResolveWorldAnimationCategory(string? activeWeapon)
    {
        if (string.IsNullOrWhiteSpace(activeWeapon))
        {
            return null;
        }

        var weapon = activeWeapon.Trim().ToLowerInvariant();
        if (weapon == "none")
        {
            return null;
        }

        if (weapon.StartsWith("weapon_knife", StringComparison.Ordinal) || weapon == "weapon_bayonet")
        {
            return "knife";
        }

        return weapon switch
        {
            "weapon_glock" or "weapon_hkp2000" or "weapon_usp_silencer" or "weapon_deagle"
                or "weapon_p250" or "weapon_fiveseven" or "weapon_tec9" or "weapon_cz75a"
                or "weapon_revolver" or "weapon_elite" or "weapon_taser"
                => "pistol",

            "weapon_hegrenade" or "weapon_flashbang" or "weapon_smokegrenade"
                or "weapon_molotov" or "weapon_incgrenade" or "weapon_decoy"
                => "grenade",

            _ => "rifle",
        };
    }

    private static string ResolveRelativeDirection(Vector3 velocity, float yawDegrees, string[] directions)
    {
        var velAngleDeg = MathF.Atan2(velocity.Y, velocity.X) * (180.0f / MathF.PI);
        // Clockwise angle from player forward (+X at yaw=0) so +90 deg world (+Y) is 'w' (left) and -90 deg is 'e' (right).
        var cwAngle = (yawDegrees - velAngleDeg) % 360.0f;
        if (cwAngle < 0.0f)
        {
            cwAngle += 360.0f;
        }

        var step = 360.0f / directions.Length;
        var index = (int)MathF.Round(cwAngle / step) % directions.Length;
        return directions[index];
    }

    private void EnsureViewmodelNodes(ResolvedWeaponAppearance resolved, bool leftHand, List<string> warnings)
    {
        if (_scene is null || _fileLoader is null)
        {
            return;
        }

        var vmKey = $"{resolved.ArmsModelPath}|{resolved.WeaponModelPath}|{resolved.AnimationClipPath}|{leftHand}";
        if (string.Equals(_loadedVmKey, vmKey, StringComparison.OrdinalIgnoreCase)
            && _vmArmsNode is not null
            && _vmWeaponNode is not null)
        {
            return;
        }

        RemoveViewmodelNodes();

        var armsPath = StripCompiledSuffix(resolved.ArmsModelPath);
        var weaponPath = StripCompiledSuffix(resolved.WeaponModelPath);

        var armsRes = _fileLoader.LoadFileCompiled(armsPath);
        if (armsRes?.DataBlock is not Model armsModel)
        {
            warnings.Add($"Could not load arms model '{armsPath}'.");
            return;
        }

        var weaponRes = _fileLoader.LoadFileCompiled(weaponPath);
        if (weaponRes?.DataBlock is not Model weaponModel)
        {
            warnings.Add($"Could not load weapon model '{weaponPath}'.");
            return;
        }

        _vmArmsNode = new ModelSceneNode(_scene, armsModel, isWorldPreview: true)
        {
            Flags = ObjectTypeFlags.DisableVisCulling | ObjectTypeFlags.NoShadows,
            RenderPasses = CustomRenderPasses.Default | CustomRenderPasses.Viewmodel
        };
        _vmArmsNode.SetActiveMeshGroups(["first_or_third_person_@2_#&firstperson_default"]);

        _vmWeaponNode = new ModelSceneNode(_scene, weaponModel)
        {
            Flags = ObjectTypeFlags.DisableVisCulling | ObjectTypeFlags.NoShadows,
            RenderPasses = CustomRenderPasses.Default | CustomRenderPasses.Viewmodel,
            Parent = _vmArmsNode
        };

        _scene.Add(_vmArmsNode, true);
        _scene.Add(_vmWeaponNode, true);
        if (leftHand)
        {
            ReverseWinding(_vmArmsNode);
            ReverseWinding(_vmWeaponNode);
        }

        if (!string.IsNullOrWhiteSpace(resolved.AnimationClipPath))
        {
            var animPath = StripCompiledSuffix(resolved.AnimationClipPath);
            var animRes = _fileLoader.LoadFileCompiled(animPath);
            if (animRes?.DataBlock is ValveResourceFormat.ResourceTypes.ModelAnimation2.AnimationClip clip)
            {
                _vmArmsNode.LoadAnimationClip(clip);
                _vmArmsNode.SetAnimationByName(clip.Name, 0f, true);
                _vmArmsNode.AnimationController.IsPaused = false;
                _vmArmsNode.AnimationController.Looping = true;

                if (clip.SecondaryAnimations.Length > 0)
                {
                    var secClip = clip.SecondaryAnimations[0];
                    var secSkel = NormalizeSkeletonName(secClip.SkeletonName);
                    var wpnSkel = NormalizeSkeletonName(weaponModel.Skeleton.Name);
                    if (!string.IsNullOrEmpty(secSkel) && !string.IsNullOrEmpty(wpnSkel)
                        && !string.Equals(secSkel, wpnSkel, StringComparison.OrdinalIgnoreCase))
                    {
                        var msg = $"Viewmodel secondary clip '{secClip.Name}' skeleton '{secClip.SkeletonName}' does not match weapon skeleton '{weaponModel.Skeleton.Name}'.";
                        warnings.Add(msg);
                        _logger.LogWarning("{Message}", msg);
                        Console.Error.WriteLine($"[cs2shot] {msg}");
                    }
                    _vmWeaponNode.LoadAnimationClip(secClip);
                    _vmWeaponNode.SetAnimationByName(secClip.Name, 0f, true);
                    _vmWeaponNode.AnimationController.IsPaused = false;
                    _vmWeaponNode.AnimationController.Looping = true;
                    _logger.LogInformation("Loaded VM clip '{Arms}' + secondary '{Sec}'", clip.Name, secClip.Name);
                }
                else
                {
                    _logger.LogInformation("Loaded VM clip '{Arms}' (no secondary clip)", clip.Name);
                }
            }
            else
            {
                warnings.Add($"Animation clip '{animPath}' not found or unsupported format.");
            }
        }

        _scene.Initialize();
        _scene.RebindLighting();
        _logger.LogInformation("VM arms enabled={A} bbox={AB} | weapon enabled={W} bbox={WB}",
            _vmArmsNode.LayerEnabled, _vmArmsNode.LocalBoundingBox,
            _vmWeaponNode.LayerEnabled, _vmWeaponNode.LocalBoundingBox);

        _loadedVmKey = vmKey;
    }

    private static readonly bool DiagEnabled =
        string.Equals(Environment.GetEnvironmentVariable("CS2SHOT_DIAG"), "1", StringComparison.Ordinal);

    private void LogWorldPlayerDiagnostics(string stage, IReadOnlyList<PlayerSnapshot> players)
    {
        if (_worldPlayers is null)
        {
            return;
        }

        var posById = players.ToDictionary(p => p.ControllerEntityId, p => p.Position.Z);
        foreach (var (entityId, modelPath, character, weapon, attachment) in _worldPlayers.GetDiagnosticSnapshots())
        {
            posById.TryGetValue(entityId, out var playerPosZ);
            var footLZ = TryGetBoneZ(character, "foot_L");
            var footRZ = TryGetBoneZ(character, "foot_R");
            var weaponInfo = weapon is null
                ? "weapon=none"
                : $"weaponVis={weapon.Visible} meshes={weapon.RenderableMeshes.Count} attach='{attachment}' " +
                  $"attachPos={character.GetChildFrame(attachment).Translation} weaponPos={weapon.Transform.Translation}";
            Console.Error.WriteLine(
                $"[cs2shot:{stage}] player={entityId} model='{modelPath}' playerZ={playerPosZ:F2} " +
                $"bboxMinZ={character.LocalBoundingBox.Min.Z:F2} footL_Z={footLZ?.ToString("F2") ?? "n/a"} " +
                $"footR_Z={footRZ?.ToString("F2") ?? "n/a"} m43={character.Transform.M43:F2} {weaponInfo}");
        }
    }

    private static float? TryGetBoneZ(ModelSceneNode model, string boneName)
    {
        var index = model.AnimationController.Skeleton.GetBoneIndex(boneName);
        if (index >= 0 && index < model.AnimationController.Pose.Length)
        {
            return model.AnimationController.Pose[index].Translation.Z;
        }

        return null;
    }

    private static string NormalizeSkeletonName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var normalized = name.Trim().Replace('\\', '/');
        var slash = normalized.LastIndexOf('/');
        if (slash >= 0)
        {
            normalized = normalized[(slash + 1)..];
        }

        if (normalized.EndsWith("_c", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^2];
        }

        if (normalized.EndsWith(".vmdl", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^5];
        }
        else if (normalized.EndsWith(".vnmskel", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^8];
        }

        foreach (var prefix in new[]
        {
            "weapon_pist_",
            "weapon_rif_",
            "weapon_smg_",
            "weapon_mach_",
            "weapon_shot_",
            "weapon_snip_",
            "weapon_eq_",
            "weapon_",
        })
        {
            if (normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                normalized = normalized[prefix.Length..];
                break;
            }
        }

        return normalized;
    }

    private static string StripCompiledSuffix(string path) =>
        path.EndsWith("_c", StringComparison.OrdinalIgnoreCase) ? path[..^2] : path;

    // Reflection reverses triangle winding. Use separate indices so shared world meshes keep their culling.
    private void ReverseWinding(ModelSceneNode model)
    {
        foreach (var call in model.RenderableMeshes.SelectMany(mesh => mesh.DrawCalls))
        {
            if (call.PrimitiveType != PrimitiveType.Triangles || call.IndexCount == 0) continue;
            var size = call.IndexSizeInBytes;
            var key = (call.IndexBuffer.Handle, call.StartIndex, call.IndexCount, size);
            if (!_mirroredIndices.TryGetValue(key, out var buffer))
            {
                var bytes = new byte[checked(call.IndexCount * size)];
                GL.GetNamedBufferSubData(call.IndexBuffer.Handle, call.StartIndex, bytes.Length, bytes);
                for (var i = 0; i < bytes.Length; i += 3 * size)
                {
                    for (var j = i; j < i + size; j++)
                        (bytes[j], bytes[j + size]) = (bytes[j + size], bytes[j]);
                }
                buffer = GraphicsDevice.CreateBuffer<byte>("Mirrored viewmodel", bytes, BufferUsage.Static);
                _mirroredIndices.Add(key, buffer);
            }
            call.IndexBuffer = new IndexDrawBuffer { Handle = buffer };
            call.StartIndex = 0;
            call.UpdateVertexArrayObject();
        }
    }

    private void UpdateViewmodelTransform(Camera cam, ViewmodelSpec spec)
    {
        if (_vmArmsNode is null)
        {
            return;
        }

        // Exact orientation convention from ValveResourceFormat.Renderer.SceneNodes.ViewmodelSceneNode
        var left = -cam.Right;
        var up = Vector3.Cross(cam.Forward, left);
        var cameraRotation = Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            left.X, left.Y, left.Z, 0f,
            up.X, up.Y, up.Z, 0f,
            cam.Forward.X, cam.Forward.Y, cam.Forward.Z, 0f,
            0f, 0f, 0f, 1f));

        var viewmodelOffsetRot =
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, -MathF.PI * 0.5f)
            * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI * 0.5f);

        var vmRot = Quaternion.Normalize(cameraRotation * viewmodelOffsetRot);

        // Baseline CS2-tuned offset expressed directly in camera axes (right, forward, up)
        // so +OffsetX = right, +OffsetY = forward, +OffsetZ = up without rotation-frame surprises.
        // With CS2 defaults (1, 1, -1), this lands at right=+3, forward=+4, up=-3.
        var signX = spec.LeftHand ? -1.0f : 1.0f;
        var rightShift = (2.0f + spec.OffsetX) * signX;
        var forwardShift = 3.0f + spec.OffsetY;
        var upShift = -2.0f + spec.OffsetZ;

        var worldOffset = cam.Right * rightShift + cam.Forward * forwardShift + cam.Up * upShift;
        var transform = Matrix4x4.CreateFromQuaternion(vmRot);
        if (spec.LeftHand) transform *= Matrix4x4.CreateReflection(new Plane(cam.Right, 0));
        transform.Translation = cam.Location + worldOffset;
        _vmArmsNode.Transform = transform;
    }

    private void SyncViewmodelWeaponBone(ValveResourceFormat.Renderer.Scene.UpdateContext updateContext)
    {
        if (_vmArmsNode is null || _vmWeaponNode is null)
        {
            return;
        }

        var ag2Player = _vmArmsNode.AnimationController.CurrentPlayer;
        if (ag2Player is null)
        {
            return;
        }

        var wpnIndex = ag2Player.Skeleton.GetBoneIndex("wpn");
        if (wpnIndex == -1)
        {
            _logger.LogWarning("Bone 'wpn' not found on arms skeleton!");
            return;
        }

        var wpnTransform = ag2Player.Pose[wpnIndex];
        _vmWeaponNode.Transform = wpnTransform * _vmArmsNode.Transform;
        _vmWeaponNode.LocalBoundingBox = _vmArmsNode.LocalBoundingBox;
        _vmWeaponNode.UpdateHierarchy(updateContext);
    }

    private void RemoveViewmodelNodes()
    {
        if (_scene is not null)
        {
            if (_vmWeaponNode is not null)
            {
                _scene.Remove(_vmWeaponNode, true);
            }
            if (_vmArmsNode is not null)
            {
                _scene.Remove(_vmArmsNode, true);
            }
        }
        _vmWeaponNode = null;
        _vmArmsNode = null;
        _loadedVmKey = null;
    }

    private void DisposeLoadedScene()
    {
        RemoveViewmodelNodes();
        _outputFramebuffer?.Delete();
        _outputFramebuffer = null;

        _mainFramebuffer?.Delete();
        _mainFramebuffer = null;

        _textRenderer = null;
        _worldPlayers?.Dispose();
        _worldPlayers = null;
        _utilityEffectPass?.Dispose();
        _utilityEffectPass = null;
        _utilityScene?.Dispose();
        _utilityScene = null;
        _dynamicObjects?.Dispose();
        _dynamicObjects = null;
        _scene = null; // owned & disposed by _renderer
        _entitySystem = null;

        _renderer?.Dispose();
        _renderer = null;

        _rendererContext?.Dispose();
        _rendererContext = null;
        foreach (var buffer in _mirroredIndices.Values) GL.DeleteBuffer(buffer);
        _mirroredIndices.Clear();

        _fileLoader?.Dispose();
        _fileLoader = null;

        _pakPackage?.Dispose();
        _pakPackage = null;

        foreach (var pkg in _extraPackages)
        {
            pkg.Dispose();
        }
        _extraPackages.Clear();

        _mapPackage?.Dispose();
        _mapPackage = null;

        _entitySystem = null;
        _loadedKey = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DisposeLoadedScene();
        _graphicsContext?.End();
        _graphicsContext = null;
        _graphicsDevice = null;
        _gl.Dispose();
    }
}
