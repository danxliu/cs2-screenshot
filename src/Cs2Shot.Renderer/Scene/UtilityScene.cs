using System.Collections;
using System.Numerics;
using Cs2Shot.Core.Models;
using ValveResourceFormat;
using ValveResourceFormat.Blocks;
using ValveResourceFormat.Renderer;
using ValveResourceFormat.Renderer.Decals;
using ValveResourceFormat.Renderer.SceneNodes;
using ValveResourceFormat.ResourceTypes;

namespace Cs2Shot.Renderer.Scene;

/// <summary>
/// Manages native CS2 <c>.vpcf_c</c> particle systems (<see cref="ParticleSceneNode"/>) driven by
/// runtime <see cref="ParticleSnapshot"/>s built from demo smoke voxel data and inferno patches.
/// </summary>
public sealed class UtilityScene : IDisposable
{
    private const float SmokeLifetimeSeconds = 18f;
    private const float DefaultVoxelSize = 20f;
    private const float SimulationStepSeconds = 1f / 64f;

    private static readonly string[] SmokeSystems =
    [
        "particles/explosions_fx/explosion_smokegrenade_voxel.vpcf",
    ];

    private static readonly string[] MolotovSystems =
    [
        "particles/inferno_fx/molotov_groundfire.vpcf",
        "particles/inferno_fx/molotov_groundfire_lighting.vpcf",
    ];

    private static readonly string[] IncendiarySystems =
    [
        "particles/inferno_fx/incendiary_groundfire.vpcf",
        "particles/inferno_fx/molotov_groundfire_lighting.vpcf",
    ];

    private readonly ValveResourceFormat.Renderer.Scene _scene;
    private readonly Dictionary<uint, SmokeState> _smokes = [];
    private readonly Dictionary<uint, InfernoState> _infernos = [];
    private readonly Dictionary<string, ManagedEffect> _effects = [];
    private readonly List<ProjectedDecalHandle> _scorchMarks = [];
    private int? _scorchMaterial;
    private bool _disposed;

    private sealed record ManagedEffect(
        string Key,
        int DataSignature,
        float TargetAgeSeconds,
        float SimulatedSeconds,
        List<ParticleSceneNode> Nodes);

    /// <summary>Creates a utility scene manager for <paramref name="scene"/>.</summary>
    public UtilityScene(ValveResourceFormat.Renderer.Scene scene)
    {
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
    }

    internal IReadOnlyCollection<SmokeState> ActiveSmokes => _smokes.Values;

    internal IReadOnlyCollection<InfernoState> ActiveInfernos => _infernos.Values;

    internal void PlaceScorchMarks()
    {
        foreach (var inferno in ActiveInfernos)
        {
            if (inferno.AgeSeconds <= 0 || inferno.AgeSeconds >= inferno.LifetimeSeconds)
            {
                continue;
            }

            // molotov_groundfire_scortch projects from -10 to +30 along the burn normal.
            _scorchMaterial ??= RegisterScorchMaterial();
            if (_scorchMaterial < 0) return;
            var progress = inferno.AgeSeconds / inferno.LifetimeSeconds;
            foreach (var patch in inferno.BurningPatches)
            {
                var normal = BurnNormal(patch);
                var seed = HashSeed(inferno.EntityId, patch.PatchIndex);
                var rotation = Quaternion.CreateFromAxisAngle(normal, seed * MathF.Tau);
                var up = Vector3.Transform(Tangent(normal), rotation);
                var width = 2f * 30f * (1.2f + 0.05f * progress);
                var box = ProjectedDecalSystem.CreateBoxTransform(patch.Position + normal * 10f, normal, up,
                    new Vector3(width, width, 40f));
                var opacity = (0.8f - seed * 0.1f) * MathF.Min(1f, inferno.AgeSeconds / 0.5f);
                var handle = _scene.ProjectedDecals.AddFollowing(_scorchMaterial.Value, box, new Vector4(Vector3.One, opacity));
                if (handle.IsValid)
                {
                    _scorchMarks.Add(handle);
                }
            }
        }
    }

    private int RegisterScorchMaterial()
    {
        var definition = ProjectedDecalDefinition.FromMaterial(_scene.RendererContext.FileLoader,
            "materials/effects/scortch_projected_cheap.vmat");
        // VRF does not evaluate the particle's dynamic mat_alpha cutoff.
        return definition == null ? -1 : _scene.ProjectedDecals.Register(definition with { AlphaCutoffSoftness = 0.85f });
    }

    internal void ClearScorchMarks()
    {
        foreach (var handle in _scorchMarks)
        {
            _scene.ProjectedDecals.Remove(handle);
        }
        _scorchMarks.Clear();
    }

    private static Vector3 BurnNormal(InfernoPatchState patch) =>
        patch.BurnNormal.LengthSquared() > 1e-4f ? Vector3.Normalize(patch.BurnNormal) : Vector3.UnitZ;

    private static float PatchRadius(float seed) => 32f + seed * 14f;

    /// <summary>Adds or updates an active smoke effect using CS2's native voxel particle system.</summary>
    public void Upsert(SmokeState smoke)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(smoke);
        _smokes[smoke.EntityId] = smoke;

        var key = SmokeKey(smoke.EntityId);
        if (!smoke.HasDetonated || smoke.AgeSeconds >= SmokeLifetimeSeconds)
        {
            RemoveEffect(key);
            return;
        }

        var sig = HashCode.Combine(smoke.VoxelUpdate, smoke.VoxelData.Count, smoke.DetonationPosition, smoke.EffectServerTick);
        if (TryAdvance(key, sig, smoke.AgeSeconds))
        {
            return;
        }

        RemoveEffect(key);
        var snapshot = BuildSmokeSnapshot(smoke);
        var nodes = SpawnSystems(SmokeSystems, smoke.DetonationPosition, snapshot, key, isSmoke: true, lifetimeSeconds: SmokeLifetimeSeconds);
        if (nodes.Count > 0)
        {
            _effects[key] = new ManagedEffect(key, sig, smoke.AgeSeconds, 0f, nodes);
        }
    }

    /// <summary>Adds or updates an active inferno effect using CS2's native groundfire particle systems.</summary>
    public void Upsert(InfernoState inferno)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(inferno);
        _infernos[inferno.EntityId] = inferno;

        var key = InfernoKey(inferno.EntityId);
        if (inferno.LifetimeSeconds <= 0f || inferno.AgeSeconds >= inferno.LifetimeSeconds || inferno.BurningPatches.Count == 0)
        {
            RemoveEffect(key);
            return;
        }

        var sig = HashCode.Combine(inferno.Kind, inferno.Position, inferno.LifetimeSeconds, inferno.EffectServerTick);
        foreach (var patch in inferno.BurningPatches)
        {
            sig = HashCode.Combine(sig, patch.PatchIndex, patch.Position, patch.BurnNormal);
        }

        if (TryAdvance(key, sig, inferno.AgeSeconds))
        {
            return;
        }

        RemoveEffect(key);
        var snapshot = BuildInfernoSnapshot(inferno);
        var systems = inferno.Kind == UtilityKind.Incendiary ? IncendiarySystems : MolotovSystems;
        var edge = BuildOutlineSnapshot(inferno, _scene.PhysicsWorld);
        var fill = BuildFillSnapshot(inferno, _scene.PhysicsWorld);
        var nodes = SpawnSystems(systems, inferno.Position, snapshot, key, isSmoke: false, lifetimeSeconds: inferno.LifetimeSeconds);
        foreach (var node in nodes)
        {
            BindSnapshotToControlPoints(node, edge, [9, 10]);
            BindSnapshotToControlPoints(node, fill, [11, 12]);
        }

        if (nodes.Count > 0)
        {
            _effects[key] = new ManagedEffect(key, sig, inferno.AgeSeconds, 0f, nodes);
        }
    }

    private const float BurnRadius = 38f;

    private static Vector3 Tangent(Vector3 normal)
    {
        var axis = MathF.Abs(normal.Y) > 0.99f ? Vector3.UnitX : Vector3.UnitY;
        return Vector3.Normalize(Vector3.Cross(axis, normal));
    }

    private static bool Blocked(PhysicsWorld? physics, Vector3 origin, Vector3 point, Vector3 normal)
    {
        if (physics == null) return false;
        var lift = normal * 8f;
        return physics.TraceRay(origin + lift, point + lift, "default").Hit;
    }

    // fire_filler.vsnap stores radial directions and a separate sprite radius in scratch_float.
    internal static ParticleSnapshot BuildFillSnapshot(InfernoState inferno, PhysicsWorld? physics)
    {
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var sizes = new List<float>();
        var opacity = new List<float>();
        // Spread the filler system's 500-particle budget across all active patches.
        var samples = Math.Min(32, 500 / Math.Max(1, inferno.BurningPatches.Count));
        const float goldenAngle = 2.399963f;
        foreach (var patch in inferno.BurningPatches)
        {
            var seed = HashSeed(inferno.EntityId, patch.PatchIndex);
            var normal = BurnNormal(patch);
            var tangent = Tangent(normal);
            for (var i = 0; i < samples; i++)
            {
                var angle = i * goldenAngle + seed * MathF.Tau;
                var radial = Vector3.Transform(tangent, Quaternion.CreateFromAxisAngle(normal, angle));
                var point = patch.Position + radial * (BurnRadius * MathF.Sqrt((float)i / samples));
                var relative = point - inferno.Position;
                if (positions.Any(p => Vector3.DistanceSquared(p, relative) < 7f * 7f)
                    || Blocked(physics, patch.Position, point, normal))
                {
                    continue;
                }

                positions.Add(relative);
                normals.Add(-radial);
                var size = 10f + 18f * HashSeed(inferno.EntityId, patch.PatchIndex * 32 + i);
                sizes.Add(size);
                opacity.Add(size / 30f);
            }
        }
        return ParticleSnapshot.Create((uint)positions.Count, new Dictionary<(string Name, string Type), IEnumerable>
        {
            [("position", "vector")] = positions.ToArray(),
            [("normal", "vector")] = normals.ToArray(),
            [("radius", "float")] = Enumerable.Repeat(60f, positions.Count).ToArray(),
            [("scratch_float", "float")] = sizes.ToArray(),
            [("opacity", "float")] = opacity.ToArray(),
        });
    }

    // Only the exposed arcs of the patch disks belong to fire_edge.vsnap.
    internal static ParticleSnapshot BuildOutlineSnapshot(InfernoState inferno, PhysicsWorld? physics)
    {
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        foreach (var patch in inferno.BurningPatches)
        {
            var normal = BurnNormal(patch);
            var tangent = Tangent(normal);
            const int samples = 48;
            for (var i = 0; i < samples; i++)
            {
                var direction = Vector3.Transform(tangent, Quaternion.CreateFromAxisAngle(normal, i * MathF.Tau / samples));
                var edge = patch.Position + direction * BurnRadius;
                if (Blocked(physics, patch.Position, edge + direction * 8f, normal) ||
                    inferno.BurningPatches.Any(other => other.PatchIndex != patch.PatchIndex &&
                        Vector3.DistanceSquared(other.Position, edge) < BurnRadius * BurnRadius))
                {
                    continue;
                }

                positions.Add(edge - inferno.Position);
                normals.Add(direction);
            }
        }

        return ParticleSnapshot.Create((uint)positions.Count, new Dictionary<(string Name, string Type), IEnumerable>
        {
            [("position", "vector")] = positions.ToArray(),
            [("normal", "vector")] = normals.ToArray(),
        });
    }

    private bool TryAdvance(string key, int signature, float age)
    {
        if (!_effects.TryGetValue(key, out var effect) || effect.DataSignature != signature || age < effect.SimulatedSeconds)
        {
            return false;
        }

        _effects[key] = effect with { TargetAgeSeconds = age };
        return true;
    }

    /// <summary>Advance to demo time and pause through the renderer's texture streaming passes.</summary>
    internal void Warmup(ValveResourceFormat.Renderer.Scene.UpdateContext baseContext)
    {
        foreach (var (key, effect) in _effects.ToArray())
        {
            if (effect.SimulatedSeconds >= effect.TargetAgeSeconds)
            {
                continue;
            }

            var remaining = effect.TargetAgeSeconds - effect.SimulatedSeconds;
            var sim = effect.SimulatedSeconds;
            var placeCtx = new ValveResourceFormat.Renderer.Scene.UpdateContext
            {
                Camera = baseContext.Camera,
                TextRenderer = baseContext.TextRenderer,
                Timestep = 0f,
                Phase = ValveResourceFormat.Renderer.Scene.UpdatePhase.Place,
            };
            foreach (var node in effect.Nodes)
            {
                node.IsPaused = false;
                node.Update(placeCtx);
            }

            while (remaining > 0.001f)
            {
                var dt = MathF.Min(SimulationStepSeconds, remaining);
                var simCtx = new ValveResourceFormat.Renderer.Scene.UpdateContext
                {
                    Camera = baseContext.Camera,
                    TextRenderer = baseContext.TextRenderer,
                    Timestep = dt,
                    Phase = ValveResourceFormat.Renderer.Scene.UpdatePhase.Simulate,
                };
                foreach (var node in effect.Nodes)
                {
                    node.Update(simCtx);
                }

                sim += dt;
                remaining -= dt;
            }

            var actCtx = new ValveResourceFormat.Renderer.Scene.UpdateContext
            {
                Camera = baseContext.Camera,
                TextRenderer = baseContext.TextRenderer,
                Timestep = 0f,
                Phase = ValveResourceFormat.Renderer.Scene.UpdatePhase.Act,
            };
            foreach (var node in effect.Nodes)
            {
                node.Update(actCtx);
                node.IsPaused = true;
                if (Environment.GetEnvironmentVariable("CS2SHOT_DIAG") == "1")
                {
                    Console.Error.WriteLine($"[cs2shot:utility:after-warmup] {node.Name} playing={node.IsPlaying} finished={node.IsFinished} visible={node.Visible} layer={node.LayerEnabled} bbox={node.LocalBoundingBox}");
                }
            }

            _effects[key] = effect with { SimulatedSeconds = sim };
        }
    }

    /// <summary>Removes managed effects whose entity identifiers are not active.</summary>
    public void RemoveMissing(ISet<uint> activeSmokeEntityIds, ISet<uint> activeInfernoEntityIds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(activeSmokeEntityIds);
        ArgumentNullException.ThrowIfNull(activeInfernoEntityIds);

        foreach (var id in _smokes.Keys.Where(id => !activeSmokeEntityIds.Contains(id)).ToArray())
        {
            _smokes.Remove(id);
            RemoveEffect(SmokeKey(id));
        }

        foreach (var id in _infernos.Keys.Where(id => !activeInfernoEntityIds.Contains(id)).ToArray())
        {
            _infernos.Remove(id);
            RemoveEffect(InfernoKey(id));
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ClearScorchMarks();
        foreach (var key in _effects.Keys.ToArray())
        {
            RemoveEffect(key);
        }

        _smokes.Clear();
        _infernos.Clear();
    }

    private List<ParticleSceneNode> SpawnSystems(
        string[] systemPaths,
        Vector3 origin,
        ParticleSnapshot snapshot,
        string keyPrefix,
        bool isSmoke,
        float lifetimeSeconds)
    {
        var nodes = new List<ParticleSceneNode>(systemPaths.Length);
        var transform = Matrix4x4.CreateTranslation(origin);

        foreach (var path in systemPaths)
        {
            var res = _scene.RendererContext.FileLoader.LoadFileCompiled(path);
            if (res?.DataBlock is not ParticleSystem system)
            {
                if (Environment.GetEnvironmentVariable("CS2SHOT_DIAG") == "1")
                {
                    Console.Error.WriteLine($"[cs2shot:utility] missing particle system '{path}'");
                }
                continue;
            }

            var node = new ParticleSceneNode(_scene, system, snapshot, preview: false, playedByEntity: true)
            {
                IsPaused = true,
                Name = $"{keyPrefix}:{Path.GetFileNameWithoutExtension(path)}",
                Transform = transform,
                Visible = true,
                Flags = ObjectTypeFlags.DisableVisCulling,
            };

            foreach (var cp in new[] { 0, 1, 9, 10, 11, 12, 21 })
            {
                node.SetControlPoint(cp, transform);
            }

            if (isSmoke)
            {
                // explosion_smokegrenade_voxel gates emitter strength & count on CP 20.X in [0..1].
                node.SetControlPoint(20, Matrix4x4.CreateTranslation(new Vector3(1f, 0f, 0f)));
                node.SetControlPoint(16, Matrix4x4.CreateTranslation(new Vector3(194f, 199f, 204f)));
            }
            else
            {
                // Groundfire uses CP 3.X for duration and Y/Z for ground tracing.
                node.SetControlPoint(3, Matrix4x4.CreateTranslation(new Vector3(lifetimeSeconds, 60f, 80f)));
            }

            node.Restart();

            _scene.Add(node, dynamic: true);
            nodes.Add(node);

            if (Environment.GetEnvironmentVariable("CS2SHOT_DIAG") == "1")
            {
                Console.Error.WriteLine($"[cs2shot:utility] spawned '{path}' particles={snapshot.NumParticles} passes={node.RenderPasses} at {origin}");
            }
        }

        return nodes;
    }

    private static void BindSnapshotToControlPoints(ParticleSceneNode node, ParticleSnapshot snapshot, int[] controlPoints)
    {
        try
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            var rendererField = typeof(ParticleSceneNode).GetField("particleRenderer", flags);
            var renderer = rendererField?.GetValue(node);
            var simProp = renderer?.GetType().GetProperty("Simulation", flags);
            var sim = simProp?.GetValue(renderer);
            var method = sim?.GetType().GetMethod("SetControlPointSnapshot", flags, [typeof(int), typeof(ParticleSnapshot)]);
            if (method is not null)
            {
                foreach (var cp in controlPoints)
                {
                    method.Invoke(sim, [cp, snapshot]);
                }
                if (Environment.GetEnvironmentVariable("CS2SHOT_DIAG") == "1")
                {
                    Console.Error.WriteLine($"[cs2shot:utility] bound snapshot ({snapshot.NumParticles} pts) to CPs on {node.Name}");
                }
            }
            else if (Environment.GetEnvironmentVariable("CS2SHOT_DIAG") == "1")
            {
                Console.Error.WriteLine($"[cs2shot:utility] SetControlPointSnapshot NOT FOUND on {sim?.GetType().FullName}");
            }
        }
        catch (Exception ex)
        {
            if (Environment.GetEnvironmentVariable("CS2SHOT_DIAG") == "1")
            {
                Console.Error.WriteLine($"[cs2shot:utility] BindSnapshotToControlPoints failed: {ex.Message}");
            }
        }
    }

    private static ParticleSnapshot BuildSmokeSnapshot(SmokeState smoke)
    {
        var decoded = SmokeVoxelDecoder.Decode(smoke.VoxelData, smoke.DetonationPosition, DefaultVoxelSize);
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var radii = new List<float>();
        var opacities = new List<float>();
        var colors = new List<Vector3>();
        var velocities = new List<Vector3>();
        var lifespans = new List<float>();
        var creationTimes = new List<float>();
        var scratchFloats = new List<float>();
        var scratchVecs = new List<Vector3>();

        var smokeColor = new Vector3(0.76f, 0.78f, 0.80f);

        if (decoded.Count > 0)
        {
            // Expand each decoded CS2 voxel into a tight cluster of overlapping smoke card points.
            foreach (var v in decoded)
            {
                var rel = v.WorldPosition - smoke.DetonationPosition;
                for (var sub = 0; sub < 4; sub++)
                {
                    var seed = HashSeed(smoke.EntityId, (v.Z * 1024 + v.Y * 32 + v.X) * 4 + sub);
                    var ox = (Frac(seed * 13.7f) - 0.5f) * 34f;
                    var oy = (Frac(seed * 29.3f) - 0.5f) * 34f;
                    var oz = (Frac(seed * 47.1f) - 0.5f) * 30f;
                    var pos = rel + new Vector3(ox, oy, oz);
                    var normal = pos.LengthSquared() > 1e-3f ? Vector3.Normalize(pos) : Vector3.UnitZ;

                    positions.Add(pos);
                    normals.Add(normal);
                    radii.Add(52f + Frac(seed * 7.9f) * 36f);
                    opacities.Add(Math.Clamp(v.Density * 0.92f, 0.55f, 1f));
                    colors.Add(smokeColor);
                    velocities.Add(Vector3.Zero);
                    lifespans.Add(18f);
                    creationTimes.Add(0f);
                    scratchFloats.Add(seed);
                    scratchVecs.Add(Vector3.Zero);
                }
            }
        }
        else
        {
            // Fallback spherical cloud around detonation center.
            const int count = 96;
            for (var i = 0; i < count; i++)
            {
                var seed = HashSeed(smoke.EntityId, i);
                var theta = MathF.Acos(1f - 2f * Frac(seed * 3.17f));
                var phi = 2f * MathF.PI * Frac(seed * 11.43f);
                var r = 18f + 108f * MathF.Pow(Frac(seed * 23.11f), 0.45f);
                var dir = new Vector3(MathF.Sin(theta) * MathF.Cos(phi), MathF.Sin(theta) * MathF.Sin(phi), MathF.Cos(theta));

                positions.Add(dir * r);
                normals.Add(dir);
                radii.Add(56f + Frac(seed * 17.3f) * 32f);
                opacities.Add(0.9f);
                colors.Add(smokeColor);
                velocities.Add(Vector3.Zero);
                lifespans.Add(18f);
                creationTimes.Add(0f);
                scratchFloats.Add(seed);
                scratchVecs.Add(Vector3.Zero);
            }
        }

        return ParticleSnapshot.Create((uint)positions.Count, new Dictionary<(string Name, string Type), IEnumerable>
        {
            [("position", "vector")] = positions.ToArray(),
            [("normal", "vector")] = normals.ToArray(),
            [("radius", "float")] = radii.ToArray(),
            [("opacity", "float")] = opacities.ToArray(),
            [("color", "vector")] = colors.ToArray(),
            [("velocity", "vector")] = velocities.ToArray(),
            [("lifespan", "float")] = lifespans.ToArray(),
            [("creation_time", "float")] = creationTimes.ToArray(),
            [("scratch_float", "float")] = scratchFloats.ToArray(),
            [("scratch_vec", "vector")] = scratchVecs.ToArray(),
        });
    }

    private static ParticleSnapshot BuildInfernoSnapshot(InfernoState inferno)
    {
        var count = inferno.BurningPatches.Count;
        var positions = new Vector3[count];
        var normals = new Vector3[count];
        var radii = new float[count];
        var opacities = new float[count];
        var scratchFloats = new float[count];

        for (var i = 0; i < count; i++)
        {
            var patch = inferno.BurningPatches[i];
            var seed = HashSeed(inferno.EntityId, patch.PatchIndex);
            positions[i] = patch.Position - inferno.Position;
            normals[i] = BurnNormal(patch);
            radii[i] = PatchRadius(seed);
            opacities[i] = 1f;
            scratchFloats[i] = seed;
        }

        return ParticleSnapshot.Create((uint)count, new Dictionary<(string Name, string Type), IEnumerable>
        {
            [("position", "vector")] = positions,
            [("normal", "vector")] = normals,
            [("radius", "float")] = radii,
            [("opacity", "float")] = opacities,
            [("scratch_float", "float")] = scratchFloats,
        });
    }

    private void RemoveEffect(string key)
    {
        if (!_effects.Remove(key, out var effect))
        {
            return;
        }

        foreach (var node in effect.Nodes)
        {
            _scene.Remove(node, dynamic: true);
            node.Delete();
        }
    }

    private static string SmokeKey(uint entityId) => $"smoke:{entityId}";
    private static string InfernoKey(uint entityId) => $"inferno:{entityId}";

    private static float HashSeed(uint entityId, int index)
    {
        var h = (entityId * 73856093u) ^ ((uint)index * 19349663u);
        h ^= h >> 13;
        h *= 1274126177u;
        h ^= h >> 16;
        return (h & 0xFFFFu) / 65535f;
    }

    private static float Frac(float x) => x - MathF.Floor(x);
}
