using System.Numerics;
using Cs2Shot.Core.Models;
using ValveResourceFormat.Renderer;
using ValveResourceFormat.Renderer.SceneNodes;
using ValveResourceFormat.Utils;

namespace Cs2Shot.Renderer.Scene;

/// <summary>Manages translucent proxy geometry for smoke and inferno effects.</summary>
public sealed class UtilityScene : IDisposable
{
    private const float SmokeRadius = 144f;
    private const float SmokeLifetimeSeconds = 18f;
    private const float InfernoPatchRadius = 22f;
    private const int SmokeLatitudeSegments = 8;
    private const int SmokeLongitudeSegments = 12;
    private const int SmokeLobeLatitudeSegments = 5;
    private const int SmokeLobeLongitudeSegments = 8;
    private const int MaxSmokeLobes = 64;
    private const int InfernoSegments = 12;

    private static readonly Color32 SmokeColor = new(178, 190, 198, 255);
    private static readonly Color32 SmokeOuterColor = new(188, 196, 204, 255);
    private static readonly Color32 SmokeCoreColor = new(148, 156, 164, 255);

    private static readonly Color32 InfernoGlowColor = new(255, 78, 16, 255);
    private static readonly Color32 InfernoOuterFlameColor = new(255, 86, 18, 255);
    private static readonly Color32 InfernoMidFlameColor = new(255, 162, 32, 255);
    private static readonly Color32 InfernoCoreFlameColor = new(255, 240, 144, 255);
    private static readonly Color32 InfernoSmokeWispColor = new(64, 60, 58, 255);

    private readonly ValveResourceFormat.Renderer.Scene _scene;
    private readonly Dictionary<string, SceneNode> _nodes = [];
    private bool _disposed;

    /// <summary>Creates a utility scene manager for <paramref name="scene"/>.</summary>
    public UtilityScene(ValveResourceFormat.Renderer.Scene scene)
    {
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
    }

    /// <summary>Adds or updates the translucent volumetric or proxy geometry for a smoke effect.</summary>
    public void Upsert(SmokeState smoke)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(smoke);

        var key = SmokeKey(smoke.EntityId);
        var coreKey = SmokeCoreKey(smoke.EntityId);
        if (!smoke.HasDetonated || smoke.AgeSeconds >= SmokeLifetimeSeconds)
        {
            RemoveNode(key);
            RemoveNode(coreKey);
            return;
        }

        var remaining = Math.Clamp(1f - (smoke.AgeSeconds / SmokeLifetimeSeconds), 0f, 1f);
        var fade = remaining * remaining * (3f - (2f * remaining));
        var voxels = SmokeVoxelDecoder.Decode(smoke.VoxelData, smoke.DetonationPosition);
        if (voxels.Count == 0)
        {
            RemoveNode(coreKey);
            var fallback = CreateSphere(smoke.DetonationPosition, SmokeRadius, SmokeColor, 0.34f * fade, key);
            ReplaceNode(key, fallback);
            return;
        }

        var selected = DownsampleVoxels(voxels, MaxSmokeLobes);
        var outerNode = CreateSmokeCloudNode(smoke.EntityId, selected, isCore: false, SmokeOuterColor, 0.24f * fade, key);
        ReplaceNode(key, outerNode);

        var coreVoxels = selected.Where(v => v.Density >= 0.7f).ToList();
        if (coreVoxels.Count == 0)
        {
            coreVoxels = selected;
        }

        var coreNode = CreateSmokeCloudNode(smoke.EntityId, coreVoxels, isCore: true, SmokeCoreColor, 0.32f * fade, coreKey);
        ReplaceNode(coreKey, coreNode);
    }

    /// <summary>Adds or updates multi-layered fire geometry at every currently-burning inferno patch.</summary>
    public void Upsert(InfernoState inferno)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(inferno);

        var activeKeys = new HashSet<string>(StringComparer.Ordinal);
        var intensity = inferno.LifetimeSeconds > 0f
            ? Math.Clamp(1f - (inferno.AgeSeconds / inferno.LifetimeSeconds), 0f, 1f)
            : 0f;

        if (intensity > 0f)
        {
            foreach (var patch in inferno.BurningPatches)
            {
                UpsertInfernoPatch(inferno.EntityId, patch, intensity, activeKeys);
            }
        }

        var prefix = InfernoPrefix(inferno.EntityId);
        foreach (var key in _nodes.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal) && !activeKeys.Contains(key)).ToArray())
        {
            RemoveNode(key);
        }
    }

    /// <summary>Removes managed effects whose entity identifiers are not active.</summary>
    public void RemoveMissing(ISet<uint> activeSmokeEntityIds, ISet<uint> activeInfernoEntityIds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(activeSmokeEntityIds);
        ArgumentNullException.ThrowIfNull(activeInfernoEntityIds);

        foreach (var key in _nodes.Keys.ToArray())
        {
            if (TryGetSmokeEntityId(key, out var smokeEntityId) && !activeSmokeEntityIds.Contains(smokeEntityId))
            {
                RemoveNode(key);
            }
            else if (TryGetInfernoEntityId(key, out var infernoEntityId) && !activeInfernoEntityIds.Contains(infernoEntityId))
            {
                RemoveNode(key);
            }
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
        foreach (var node in _nodes.Values)
        {
            _scene.Remove(node, dynamic: true);
            node.Delete();
        }

        _nodes.Clear();
    }

    private void UpsertInfernoPatch(uint entityId, InfernoPatchState patch, float intensity, HashSet<string> activeKeys)
    {
        var baseKey = InfernoKey(entityId, patch.PatchIndex);
        var up = patch.BurnNormal.LengthSquared() > 1e-6f
            ? Vector3.Normalize(patch.BurnNormal)
            : Vector3.UnitZ;
        BuildTangentBasis(up, out var tangent, out var bitangent);

        var glowKey = $"{baseKey}:glow";
        activeKeys.Add(glowKey);
        var glowRadius = InfernoPatchRadius * (0.95f + (0.25f * intensity));
        ReplaceNode(glowKey, CreateOrientedDisk(patch.Position, up, tangent, bitangent, glowRadius, InfernoGlowColor, 0.62f * intensity, glowKey));

        var plumeCount = 3 + (int)(HashUint(entityId, patch.PatchIndex, 1) & 1u);
        var outerVerts = new List<SimpleVertexNormal>(plumeCount * 5);
        var outerTris = new List<int>(plumeCount * 12);
        var midVerts = new List<SimpleVertexNormal>(plumeCount * 5);
        var midTris = new List<int>(plumeCount * 12);
        var coreVerts = new List<SimpleVertexNormal>(plumeCount * 5);
        var coreTris = new List<int>(plumeCount * 12);

        var heightScale = 0.45f + (0.55f * intensity);
        var maxTipHeight = 0f;
        var maxTipCenter = patch.Position;

        for (var i = 0; i < plumeCount; i++)
        {
            var angle = (2f * MathF.PI * i / plumeCount) + (HashFloat(entityId, patch.PatchIndex, 10 + i) * 0.9f);
            var radialOffset = (3f + (HashFloat(entityId, patch.PatchIndex, 20 + i) * 7f)) * (0.7f + (0.3f * intensity));
            var plumeBase = patch.Position
                + (up * 1f)
                + (tangent * (MathF.Cos(angle) * radialOffset))
                + (bitangent * (MathF.Sin(angle) * radialOffset));

            var tiltAngle = angle + ((HashFloat(entityId, patch.PatchIndex, 30 + i) - 0.5f) * 1.1f);
            var tiltAmount = 3f + (HashFloat(entityId, patch.PatchIndex, 40 + i) * 6f);
            var plumeHeight = (28f + (HashFloat(entityId, patch.PatchIndex, 50 + i) * 27f)) * heightScale;
            var plumeRadius = (9.5f + (HashFloat(entityId, patch.PatchIndex, 60 + i) * 4f)) * (0.75f + (0.25f * intensity));

            var lean = (tangent * (MathF.Cos(tiltAngle) * tiltAmount)) + (bitangent * (MathF.Sin(tiltAngle) * tiltAmount));

            if (plumeHeight > maxTipHeight)
            {
                maxTipHeight = plumeHeight;
                maxTipCenter = plumeBase + (up * plumeHeight) + lean;
            }

            AppendFlamePlume(outerVerts, outerTris, plumeBase, up, tangent, bitangent, plumeRadius, plumeHeight, lean, angle, InfernoOuterFlameColor);
            AppendFlamePlume(midVerts, midTris, plumeBase + (up * 0.5f), up, tangent, bitangent, plumeRadius * 0.72f, plumeHeight * 0.76f, lean * 0.75f, angle + 0.35f, InfernoMidFlameColor);
            AppendFlamePlume(coreVerts, coreTris, plumeBase + (up * 1f), up, tangent, bitangent, plumeRadius * 0.45f, plumeHeight * 0.48f, lean * 0.45f, angle + 0.7f, InfernoCoreFlameColor);
        }

        var outerKey = $"{baseKey}:outer";
        var midKey = $"{baseKey}:mid";
        var coreKey = $"{baseKey}:core";
        var smokeKey = $"{baseKey}:smoke";

        activeKeys.Add(outerKey);
        activeKeys.Add(midKey);
        activeKeys.Add(coreKey);
        activeKeys.Add(smokeKey);

        ReplaceNode(outerKey, CreateBoundedNode(outerVerts, outerTris, InfernoOuterFlameColor, 0.48f * intensity, outerKey));
        ReplaceNode(midKey, CreateBoundedNode(midVerts, midTris, InfernoMidFlameColor, 0.62f * intensity, midKey));
        ReplaceNode(coreKey, CreateBoundedNode(coreVerts, coreTris, InfernoCoreFlameColor, 0.78f * intensity, coreKey));

        var wispCenter = maxTipCenter + (up * (7f + (4f * intensity)));
        var wispRadius = 7.5f + (3f * intensity);
        ReplaceNode(smokeKey, CreateLowPolySphere(wispCenter, wispRadius, InfernoSmokeWispColor, 0.22f * intensity, smokeKey));
    }

    private SceneNode CreateSmokeCloudNode(
        uint entityId,
        IReadOnlyList<DecodedSmokeVoxel> voxels,
        bool isCore,
        Color32 color,
        float alpha,
        string key)
    {
        var verticesPerLobe = (SmokeLobeLatitudeSegments + 1) * SmokeLobeLongitudeSegments;
        var trianglesPerLobe = SmokeLobeLatitudeSegments * SmokeLobeLongitudeSegments * 6;
        var vertices = new List<SimpleVertexNormal>(voxels.Count * verticesPerLobe);
        var triangles = new List<int>(voxels.Count * trianglesPerLobe);

        foreach (var voxel in voxels)
        {
            var salt = ((voxel.X * 73856093) ^ (voxel.Y * 19349663) ^ (voxel.Z * 83492791)) & 0x7FFF;
            var jitter = new Vector3(
                (HashFloat(entityId, salt, 101) - 0.5f) * 8f,
                (HashFloat(entityId, salt, 102) - 0.5f) * 8f,
                (HashFloat(entityId, salt, 103) - 0.5f) * 6f);

            var radius = isCore
                ? 20f + (6f * voxel.Density)
                : 28f + (10f * voxel.Density);

            AppendSphere(vertices, triangles, voxel.WorldPosition + jitter, radius, color, SmokeLobeLatitudeSegments, SmokeLobeLongitudeSegments);
        }

        return CreateBoundedNode(vertices, triangles, color, alpha, key);
    }

    private static List<DecodedSmokeVoxel> DownsampleVoxels(IReadOnlyList<DecodedSmokeVoxel> voxels, int maxCount)
    {
        if (voxels.Count <= maxCount)
        {
            return voxels as List<DecodedSmokeVoxel> ?? [.. voxels];
        }

        var result = new List<DecodedSmokeVoxel>(maxCount);
        var step = (double)voxels.Count / maxCount;
        for (var i = 0; i < maxCount; i++)
        {
            var index = Math.Min((int)(i * step), voxels.Count - 1);
            result.Add(voxels[index]);
        }

        return result;
    }

    private SceneNode CreateSphere(Vector3 center, float radius, Color32 color, float alpha, string key)
    {
        var vertices = new List<SimpleVertexNormal>((SmokeLatitudeSegments + 1) * SmokeLongitudeSegments);
        var triangles = new List<int>(SmokeLatitudeSegments * SmokeLongitudeSegments * 6);
        AppendSphere(vertices, triangles, center, radius, color, SmokeLatitudeSegments, SmokeLongitudeSegments);
        return CreateNode(vertices, triangles, center - new Vector3(radius), center + new Vector3(radius), color, alpha, key);
    }

    private SceneNode CreateLowPolySphere(Vector3 center, float radius, Color32 color, float alpha, string key)
    {
        var vertices = new List<SimpleVertexNormal>((SmokeLobeLatitudeSegments + 1) * SmokeLobeLongitudeSegments);
        var triangles = new List<int>(SmokeLobeLatitudeSegments * SmokeLobeLongitudeSegments * 6);
        AppendSphere(vertices, triangles, center, radius, color, SmokeLobeLatitudeSegments, SmokeLobeLongitudeSegments);
        return CreateNode(vertices, triangles, center - new Vector3(radius), center + new Vector3(radius), color, alpha, key);
    }

    private static void AppendSphere(
        List<SimpleVertexNormal> vertices,
        List<int> triangles,
        Vector3 center,
        float radius,
        Color32 color,
        int latitudeSegments,
        int longitudeSegments)
    {
        var baseVertex = vertices.Count;

        for (var latitude = 0; latitude <= latitudeSegments; latitude++)
        {
            var theta = MathF.PI * latitude / latitudeSegments;
            var sinTheta = MathF.Sin(theta);
            var cosTheta = MathF.Cos(theta);

            for (var longitude = 0; longitude < longitudeSegments; longitude++)
            {
                var phi = 2f * MathF.PI * longitude / longitudeSegments;
                var normal = new Vector3(sinTheta * MathF.Cos(phi), sinTheta * MathF.Sin(phi), cosTheta);
                vertices.Add(new(center + (normal * radius), color, normal));
            }
        }

        for (var latitude = 0; latitude < latitudeSegments; latitude++)
        {
            for (var longitude = 0; longitude < longitudeSegments; longitude++)
            {
                var current = baseVertex + (latitude * longitudeSegments) + longitude;
                var next = baseVertex + (latitude * longitudeSegments) + ((longitude + 1) % longitudeSegments);
                var below = current + longitudeSegments;
                var belowNext = next + longitudeSegments;

                if (latitude > 0)
                {
                    triangles.Add(current);
                    triangles.Add(next);
                    triangles.Add(below);
                }

                if (latitude < latitudeSegments - 1)
                {
                    triangles.Add(next);
                    triangles.Add(belowNext);
                    triangles.Add(below);
                }
            }
        }
    }

    private SceneNode CreateOrientedDisk(
        Vector3 position,
        Vector3 up,
        Vector3 tangent,
        Vector3 bitangent,
        float radius,
        Color32 color,
        float alpha,
        string key)
    {
        var vertices = new List<SimpleVertexNormal>(InfernoSegments + 1);
        var triangles = new List<int>(InfernoSegments * 3);
        var center = position + (up * 0.75f);
        vertices.Add(new(center, color, up));

        for (var segment = 0; segment < InfernoSegments; segment++)
        {
            var angle = 2f * MathF.PI * segment / InfernoSegments;
            var offset = (tangent * (MathF.Cos(angle) * radius)) + (bitangent * (MathF.Sin(angle) * radius));
            vertices.Add(new(center + offset, color, up));
        }

        for (var segment = 0; segment < InfernoSegments; segment++)
        {
            triangles.Add(0);
            triangles.Add(segment + 1);
            triangles.Add(((segment + 1) % InfernoSegments) + 1);
        }

        return CreateBoundedNode(vertices, triangles, color, alpha, key);
    }

    private static void AppendFlamePlume(
        List<SimpleVertexNormal> vertices,
        List<int> triangles,
        Vector3 baseCenter,
        Vector3 up,
        Vector3 tangent,
        Vector3 bitangent,
        float baseRadius,
        float height,
        Vector3 tipLean,
        float rotationAngle,
        Color32 color)
    {
        var baseIndex = vertices.Count;
        var tip = baseCenter + (up * height) + tipLean;

        for (var i = 0; i < 4; i++)
        {
            var angle = rotationAngle + (i * MathF.PI * 0.5f);
            var radial = (tangent * MathF.Cos(angle)) + (bitangent * MathF.Sin(angle));
            var normal = Vector3.Normalize(radial + (up * 0.35f));
            vertices.Add(new(baseCenter + (radial * baseRadius), color, normal));
        }

        vertices.Add(new(tip, color, up));
        var tipIndex = baseIndex + 4;

        for (var i = 0; i < 4; i++)
        {
            var next = (i + 1) % 4;
            triangles.Add(baseIndex + i);
            triangles.Add(baseIndex + next);
            triangles.Add(tipIndex);
        }
    }

    private SceneNode CreateBoundedNode(
        List<SimpleVertexNormal> vertices,
        List<int> triangles,
        Color32 color,
        float alpha,
        string key)
    {
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        foreach (var vertex in vertices)
        {
            min = Vector3.Min(min, vertex.Position);
            max = Vector3.Max(max, vertex.Position);
        }

        return CreateNode(vertices, triangles, min, max, color, alpha, key);
    }

    private SceneNode CreateNode(
        List<SimpleVertexNormal> vertices,
        List<int> triangles,
        Vector3 minimum,
        Vector3 maximum,
        Color32 color,
        float alpha,
        string key)
    {
        return new NavMeshSceneNode(_scene, vertices, triangles, [])
        {
            Name = key,
            LocalBoundingBox = new AABB(minimum, maximum),
            Tint = new Vector3(color.R / 255f, color.G / 255f, color.B / 255f),
            Alpha = alpha,
            RenderPasses = CustomRenderPasses.Translucent,
        };
    }

    private void ReplaceNode(string key, SceneNode node)
    {
        RemoveNode(key);
        _scene.Add(node, dynamic: true);
        _nodes[key] = node;
    }

    private void RemoveNode(string key)
    {
        if (!_nodes.Remove(key, out var node))
        {
            return;
        }

        _scene.Remove(node, dynamic: true);
        node.Delete();
    }

    private static void BuildTangentBasis(Vector3 up, out Vector3 tangent, out Vector3 bitangent)
    {
        var reference = MathF.Abs(up.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
        tangent = Vector3.Normalize(Vector3.Cross(reference, up));
        bitangent = Vector3.Cross(up, tangent);
    }

    private static uint HashUint(uint entityId, int patchIndex, int salt)
    {
        unchecked
        {
            var h = entityId * 0x9E3779B1u;
            h ^= (uint)patchIndex * 0x85EBCA77u;
            h ^= (uint)salt * 0xC2B2AE3Du;
            h ^= h >> 16;
            h *= 0x85EBCA6Bu;
            h ^= h >> 13;
            h *= 0xC2B2AE35u;
            h ^= h >> 16;
            return h;
        }
    }

    private static float HashFloat(uint entityId, int patchIndex, int salt) =>
        (HashUint(entityId, patchIndex, salt) & 0x00FFFFFFu) / 16777216f;

    private static string SmokeKey(uint entityId) => $"smoke:{entityId}";

    private static string SmokeCoreKey(uint entityId) => $"smoke:{entityId}:core";

    private static string InfernoPrefix(uint entityId) => $"inferno:{entityId}:";

    private static string InfernoKey(uint entityId, int patchIndex) => $"{InfernoPrefix(entityId)}{patchIndex}";

    private static bool TryGetSmokeEntityId(string key, out uint entityId)
    {
        entityId = 0;
        if (!key.StartsWith("smoke:", StringComparison.Ordinal))
        {
            return false;
        }

        var start = "smoke:".Length;
        var separator = key.IndexOf(':', start);
        var span = separator > 0 ? key.AsSpan(start, separator - start) : key.AsSpan(start);
        return uint.TryParse(span, out entityId);
    }

    private static bool TryGetInfernoEntityId(string key, out uint entityId)
    {
        entityId = 0;
        if (!key.StartsWith("inferno:", StringComparison.Ordinal))
        {
            return false;
        }

        var separator = key.IndexOf(':', "inferno:".Length);
        return separator > 0 && uint.TryParse(key.AsSpan("inferno:".Length, separator - "inferno:".Length), out entityId);
    }
}
