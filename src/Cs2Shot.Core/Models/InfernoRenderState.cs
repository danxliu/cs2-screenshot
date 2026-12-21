using System.Collections.ObjectModel;
using System.Numerics;

namespace Cs2Shot.Core.Models;

/// <summary>
/// Immutable, parser-independent render contract for an inferno fire effect.
/// The effect is team-independent: consumers choose its visual treatment without
/// using team ownership or modifying the captured patch geometry.
/// </summary>
public sealed class InfernoRenderState
{
    private InfernoRenderState(
        uint entityId,
        UtilityKind kind,
        Vector3 position,
        uint? effectServerTick,
        float lifetimeSeconds,
        float ageSeconds,
        IReadOnlyList<InfernoPatchRenderState> burningPatches)
    {
        EntityId = entityId;
        Kind = kind;
        Position = position;
        EffectServerTick = effectServerTick;
        LifetimeSeconds = lifetimeSeconds;
        AgeSeconds = ageSeconds;
        NormalizedAge = lifetimeSeconds > 0f ? ageSeconds / lifetimeSeconds : 1f;
        IsActive = lifetimeSeconds > 0f && ageSeconds < lifetimeSeconds;
        NormalizedIntensity = IsActive ? 1f - NormalizedAge : 0f;
        BurningPatches = burningPatches;
    }

    /// <summary>Source inferno entity identifier.</summary>
    public uint EntityId { get; }

    /// <summary>Whether the source utility was a molotov or incendiary.</summary>
    public UtilityKind Kind { get; }

    /// <summary>Original inferno entity position in world coordinates.</summary>
    public Vector3 Position { get; }

    /// <summary>Server tick at which the fire effect began, when available.</summary>
    public uint? EffectServerTick { get; }

    /// <summary>Sanitized configured effect lifetime in seconds.</summary>
    public float LifetimeSeconds { get; }

    /// <summary>Sanitized effect age in seconds, clamped to its lifetime.</summary>
    public float AgeSeconds { get; }

    /// <summary>Age divided by lifetime, normalized to [0, 1]. Zero-lifetime effects are complete.</summary>
    public float NormalizedAge { get; }

    /// <summary>True while the effect has a positive lifetime and has not reached its end.</summary>
    public bool IsActive { get; }

    /// <summary>Linear remaining-lifetime intensity, normalized to [0, 1].</summary>
    public float NormalizedIntensity { get; }

    /// <summary>
    /// Immutable copy of the currently burning patches. Positions and burn normals
    /// are retained exactly as captured; they are not centered, offset, or normalized.
    /// </summary>
    public IReadOnlyList<InfernoPatchRenderState> BurningPatches { get; }

    /// <summary>Creates a normalized render contract from the parser-independent inferno state.</summary>
    public static InfernoRenderState FromInferno(InfernoState inferno)
    {
        ArgumentNullException.ThrowIfNull(inferno);

        var lifetime = IsFinite(inferno.LifetimeSeconds) && inferno.LifetimeSeconds > 0f
            ? inferno.LifetimeSeconds
            : 0f;
        var age = IsFinite(inferno.AgeSeconds) && inferno.AgeSeconds > 0f
            ? inferno.AgeSeconds
            : 0f;
        age = lifetime > 0f ? MathF.Min(age, lifetime) : 0f;

        var patches = inferno.BurningPatches is null
            ? Array.Empty<InfernoPatchRenderState>()
            : inferno.BurningPatches
                .Where(patch => patch is not null)
                .Select(patch => new InfernoPatchRenderState(
                    patch.InfernoEntityId,
                    patch.PatchIndex,
                    patch.Position,
                    patch.BurnNormal))
                .ToArray();

        return new InfernoRenderState(
            inferno.EntityId,
            inferno.Kind,
            inferno.Position,
            inferno.EffectServerTick,
            lifetime,
            age,
            new ReadOnlyCollection<InfernoPatchRenderState>(patches));
    }

    /// <summary>Creates render contracts for every inferno in a utility snapshot.</summary>
    public static IReadOnlyList<InfernoRenderState> FromUtilitySnapshot(UtilitySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var states = snapshot.Infernos is null
            ? Array.Empty<InfernoRenderState>()
            : snapshot.Infernos
                .Where(inferno => inferno is not null)
                .Select(FromInferno)
                .ToArray();
        return new ReadOnlyCollection<InfernoRenderState>(states);
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}

/// <summary>A burning patch for rendering, retaining its captured world-space geometry.</summary>
public readonly record struct InfernoPatchRenderState(
    uint InfernoEntityId,
    int PatchIndex,
    Vector3 Position,
    Vector3 BurnNormal);
