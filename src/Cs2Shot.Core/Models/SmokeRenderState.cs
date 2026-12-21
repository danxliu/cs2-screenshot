using System.Numerics;

namespace Cs2Shot.Core.Models;

/// <summary>
/// Parser-independent, immutable rendering and visibility approximation for a smoke effect.
/// Voxel bytes are retained as an opaque payload: their coordinate layout is not specified here.
/// </summary>
public sealed class SmokeRenderState
{
    public const float DefaultLifetimeSeconds = 18f;
    public const float DefaultRadius = 144f;

    private const float MaximumRadius = 1_000_000f;
    private const float MaximumWorldCoordinate = 10_000_000f;

    private SmokeRenderState(
        uint entityId,
        Vector3 detonationPosition,
        float ageSeconds,
        float lifetimeSeconds,
        float radius,
        bool hasDetonated,
        int voxelUpdate,
        IReadOnlyList<byte>? voxelData)
    {
        EntityId = entityId;
        DetonationPosition = SanitizePosition(detonationPosition);
        AgeSeconds = IsFiniteNonNegative(ageSeconds) ? ageSeconds : 0f;
        LifetimeSeconds = IsFinitePositive(lifetimeSeconds) ? lifetimeSeconds : 0f;
        Radius = IsFinitePositive(radius) ? MathF.Min(radius, MaximumRadius) : 0f;
        HasDetonated = hasDetonated;
        VoxelUpdate = voxelUpdate;
        VoxelData = Array.AsReadOnly(voxelData?.ToArray() ?? Array.Empty<byte>());
        Bounds = SmokeRenderBounds.FromSphere(DetonationPosition, Radius);

        var progress = LifetimeSeconds <= 0f ? 1f : System.Math.Clamp(AgeSeconds / LifetimeSeconds, 0f, 1f);
        var remaining = 1f - progress;
        // Smooth fade avoids a visible density discontinuity at the end of the effect.
        TemporalDensity = HasDetonated ? remaining * remaining * (3f - (2f * remaining)) : 0f;
    }

    public uint EntityId { get; }
    public Vector3 DetonationPosition { get; }
    public float AgeSeconds { get; }
    public float LifetimeSeconds { get; }
    public float Radius { get; }
    public SmokeRenderBounds Bounds { get; }
    public bool HasDetonated { get; }
    public bool IsActive => HasDetonated && TemporalDensity > 0f && Radius > 0f;

    /// <summary>Current center density after lifetime fading, normalized to [0, 1].</summary>
    public float TemporalDensity { get; }

    /// <summary>Opaque network payload. It is not interpreted as world-space voxel coordinates.</summary>
    public IReadOnlyList<byte> VoxelData { get; }

    /// <summary>Networked voxel payload update counter.</summary>
    public int VoxelUpdate { get; }

    /// <summary>False because the snapshot contract does not define voxel coordinate semantics.</summary>
    public bool VoxelCoordinatesKnown => false;

    /// <summary>
    /// Maps detached utility state into a normalized smoke render state. Lifetime and radius are
    /// rendering approximations and can be overridden by the caller when a title-specific value is known.
    /// </summary>
    public static SmokeRenderState FromSnapshot(
        SmokeState snapshot,
        float lifetimeSeconds = DefaultLifetimeSeconds,
        float radius = DefaultRadius)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return new SmokeRenderState(
            snapshot.EntityId,
            snapshot.DetonationPosition,
            snapshot.AgeSeconds,
            lifetimeSeconds,
            radius,
            snapshot.HasDetonated,
            snapshot.VoxelUpdate,
            snapshot.VoxelData);
    }

    /// <summary>Creates a smoke render state from normalized values without parser dependencies.</summary>
    public static SmokeRenderState Create(
        Vector3 detonationPosition,
        float ageSeconds,
        float lifetimeSeconds = DefaultLifetimeSeconds,
        float radius = DefaultRadius,
        bool hasDetonated = true,
        IReadOnlyList<byte>? voxelData = null,
        int voxelUpdate = 0,
        uint entityId = 0)
    {
        return new SmokeRenderState(
            entityId,
            detonationPosition,
            ageSeconds,
            lifetimeSeconds,
            radius,
            hasDetonated,
            voxelUpdate,
            voxelData);
    }

    /// <summary>
    /// Evaluates a deterministic, radially-faded density approximation at a world-space point.
    /// The opaque voxel payload is intentionally not sampled.
    /// </summary>
    public float GetDensity(Vector3 worldPosition)
    {
        if (!IsActive)
        {
            return 0f;
        }

        worldPosition = SanitizePosition(worldPosition);
        if (!Bounds.Contains(worldPosition))
        {
            return 0f;
        }

        var offset = worldPosition - DetonationPosition;
        var normalizedDistanceSquared = (offset.X / Radius * (offset.X / Radius))
            + (offset.Y / Radius * (offset.Y / Radius))
            + (offset.Z / Radius * (offset.Z / Radius));
        if (!float.IsFinite(normalizedDistanceSquared) || normalizedDistanceSquared >= 1f)
        {
            return 0f;
        }

        // A smooth radial profile with maximum density at the detonation point and zero at the edge.
        var radialRemaining = 1f - normalizedDistanceSquared;
        return System.Math.Clamp(TemporalDensity * radialRemaining * radialRemaining, 0f, 1f);
    }

    /// <summary>
    /// Estimates visibility through smoke along a segment. Returns transmission in [0, 1], where
    /// 1 is clear and 0 is fully obscured. This is a stable sampling approximation, not game physics.
    /// </summary>
    public float GetVisibilityTransmission(Vector3 from, Vector3 to, int sampleCount = 24)
    {
        if (!IsActive)
        {
            return 1f;
        }

        from = SanitizePosition(from);
        to = SanitizePosition(to);
        sampleCount = System.Math.Clamp(sampleCount, 1, 256);

        var segment = to - from;
        var segmentLength = segment.Length();
        if (!float.IsFinite(segmentLength) || segmentLength <= float.Epsilon)
        {
            return System.Math.Clamp(MathF.Exp(-2f * GetDensity(from)), 0f, 1f);
        }

        var densitySum = 0f;
        for (var index = 0; index < sampleCount; index++)
        {
            var fraction = (index + 0.5f) / sampleCount;
            densitySum += GetDensity(from + (segment * fraction));
        }

        var averageDensity = densitySum / sampleCount;
        var opticalDepth = averageDensity * (segmentLength / (Radius * 2f)) * 4f;
        return System.Math.Clamp(MathF.Exp(-opticalDepth), 0f, 1f);
    }

    /// <summary>Returns whether the segment is substantially obscured by this smoke.</summary>
    public bool IsOccluded(Vector3 from, Vector3 to, float transmissionThreshold = 0.5f, int sampleCount = 24)
    {
        if (!float.IsFinite(transmissionThreshold))
        {
            transmissionThreshold = 0.5f;
        }

        transmissionThreshold = System.Math.Clamp(transmissionThreshold, 0f, 1f);
        return GetVisibilityTransmission(from, to, sampleCount) < transmissionThreshold;
    }

    private static Vector3 SanitizePosition(Vector3 position) => new(
        SanitizeCoordinate(position.X),
        SanitizeCoordinate(position.Y),
        SanitizeCoordinate(position.Z));

    private static float SanitizeCoordinate(float value) =>
        float.IsFinite(value) ? System.Math.Clamp(value, -MaximumWorldCoordinate, MaximumWorldCoordinate) : 0f;

    private static bool IsFinitePositive(float value) => float.IsFinite(value) && value > 0f;

    private static bool IsFiniteNonNegative(float value) => float.IsFinite(value) && value >= 0f;
}

/// <summary>Axis-aligned world bounds enclosing the smoke density approximation.</summary>
public readonly record struct SmokeRenderBounds(Vector3 Minimum, Vector3 Maximum)
{
    public bool Contains(Vector3 position) =>
        float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z)
        && position.X >= Minimum.X && position.X <= Maximum.X
        && position.Y >= Minimum.Y && position.Y <= Maximum.Y
        && position.Z >= Minimum.Z && position.Z <= Maximum.Z;

    internal static SmokeRenderBounds FromSphere(Vector3 center, float radius)
    {
        var extent = new Vector3(radius);
        return new SmokeRenderBounds(center - extent, center + extent);
    }
}
