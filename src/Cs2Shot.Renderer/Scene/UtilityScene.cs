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
    private const int InfernoSegments = 12;

    private static readonly Color32 SmokeColor = new(178, 190, 198, 255);
    private static readonly Color32 InfernoColor = new(255, 104, 24, 255);

    private readonly ValveResourceFormat.Renderer.Scene _scene;
    private readonly Dictionary<string, SceneNode> _nodes = [];
    private bool _disposed;

    /// <summary>Creates a utility scene manager for <paramref name="scene"/>.</summary>
    public UtilityScene(ValveResourceFormat.Renderer.Scene scene)
    {
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
    }

    /// <summary>Adds or updates the translucent proxy for a smoke effect.</summary>
    public void Upsert(SmokeState smoke)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(smoke);

        var key = SmokeKey(smoke.EntityId);
        if (!smoke.HasDetonated || smoke.AgeSeconds >= SmokeLifetimeSeconds)
        {
            RemoveNode(key);
            return;
        }

        var remaining = Math.Clamp(1f - (smoke.AgeSeconds / SmokeLifetimeSeconds), 0f, 1f);
        var center = smoke.DetonationPosition;
        var node = CreateSphere(center, SmokeRadius, SmokeColor, 0.34f * remaining, key);
        ReplaceNode(key, node);
    }

    /// <summary>Adds or updates proxy geometry at every currently-burning inferno patch.</summary>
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
                var key = InfernoKey(inferno.EntityId, patch.PatchIndex);
                activeKeys.Add(key);
                var node = CreateDisk(patch.Position, InfernoPatchRadius, InfernoColor, 0.78f * intensity, key);
                ReplaceNode(key, node);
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

    private SceneNode CreateSphere(Vector3 center, float radius, Color32 color, float alpha, string key)
    {
        var vertices = new List<SimpleVertexNormal>((SmokeLatitudeSegments + 1) * SmokeLongitudeSegments);
        var triangles = new List<int>(SmokeLatitudeSegments * SmokeLongitudeSegments * 6);

        for (var latitude = 0; latitude <= SmokeLatitudeSegments; latitude++)
        {
            var theta = MathF.PI * latitude / SmokeLatitudeSegments;
            var sinTheta = MathF.Sin(theta);
            var cosTheta = MathF.Cos(theta);

            for (var longitude = 0; longitude < SmokeLongitudeSegments; longitude++)
            {
                var phi = 2f * MathF.PI * longitude / SmokeLongitudeSegments;
                var normal = new Vector3(sinTheta * MathF.Cos(phi), sinTheta * MathF.Sin(phi), cosTheta);
                vertices.Add(new(center + (normal * radius), color, normal));
            }
        }

        for (var latitude = 0; latitude < SmokeLatitudeSegments; latitude++)
        {
            for (var longitude = 0; longitude < SmokeLongitudeSegments; longitude++)
            {
                var current = latitude * SmokeLongitudeSegments + longitude;
                var next = latitude * SmokeLongitudeSegments + ((longitude + 1) % SmokeLongitudeSegments);
                var below = current + SmokeLongitudeSegments;
                var belowNext = next + SmokeLongitudeSegments;

                if (latitude > 0)
                {
                    triangles.Add(current);
                    triangles.Add(next);
                    triangles.Add(below);
                }

                if (latitude < SmokeLatitudeSegments - 1)
                {
                    triangles.Add(next);
                    triangles.Add(belowNext);
                    triangles.Add(below);
                }
            }
        }

        return CreateNode(vertices, triangles, center - new Vector3(radius), center + new Vector3(radius), color, alpha, key);
    }

    private SceneNode CreateDisk(Vector3 position, float radius, Color32 color, float alpha, string key)
    {
        var vertices = new List<SimpleVertexNormal>(InfernoSegments + 1);
        var triangles = new List<int>(InfernoSegments * 3);
        var center = position + new Vector3(0f, 0f, 1f);
        var normal = Vector3.UnitZ;
        vertices.Add(new(center, color, normal));

        for (var segment = 0; segment < InfernoSegments; segment++)
        {
            var angle = 2f * MathF.PI * segment / InfernoSegments;
            vertices.Add(new(center + new Vector3(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius, 0f), color, normal));
        }

        for (var segment = 0; segment < InfernoSegments; segment++)
        {
            triangles.Add(0);
            triangles.Add(segment + 1);
            triangles.Add((segment + 1) % InfernoSegments + 1);
        }

        var extent = new Vector3(radius, radius, 0.5f);
        return CreateNode(vertices, triangles, center - extent, center + extent, color, alpha, key);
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

    private static string SmokeKey(uint entityId) => $"smoke:{entityId}";

    private static string InfernoPrefix(uint entityId) => $"inferno:{entityId}:";

    private static string InfernoKey(uint entityId, int patchIndex) => $"{InfernoPrefix(entityId)}{patchIndex}";

    private static bool TryGetSmokeEntityId(string key, out uint entityId)
    {
        entityId = 0;
        return key.StartsWith("smoke:", StringComparison.Ordinal)
            && uint.TryParse(key.AsSpan("smoke:".Length), out entityId);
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
