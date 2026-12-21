namespace Cs2Shot.Core.Models;

/// <summary>Curve applied while a flash effect fades from its peak intensity to zero.</summary>
public enum FlashFadeCurve
{
    Linear,
    SmoothStep,
    EaseOutQuadratic
}

/// <summary>
/// Parser-independent, immutable visual state for a player's flash effect.
/// Wash opacity is deliberately limited so the effect never obscures the frame;
/// symbol opacity is exposed separately for a more legible indicator.
/// </summary>
public sealed class FlashEffectState
{
    /// <summary>Maximum opacity of the white screen wash.</summary>
    public const float MaximumWashOpacity = 0.35f;

    /// <summary>Intensity at or above which the player is considered fully blinded.</summary>
    public const float FullyBlindedThreshold = 0.95f;

    private FlashEffectState(
        float durationSeconds,
        float elapsedSeconds,
        float normalizedIntensity,
        float fadeFactor,
        FlashFadeCurve fadeCurve)
    {
        DurationSeconds = durationSeconds;
        ElapsedSeconds = elapsedSeconds;
        NormalizedIntensity = normalizedIntensity;
        FadeCurve = fadeCurve;
        FadeFactor = fadeFactor;
        WashOpacity = System.Math.Min(MaximumWashOpacity, normalizedIntensity * MaximumWashOpacity);
        SymbolOpacity = normalizedIntensity;
        IsFullyBlinded = normalizedIntensity >= FullyBlindedThreshold;
    }

    /// <summary>Configured lifetime of the flash, in seconds.</summary>
    public float DurationSeconds { get; }

    /// <summary>Sanitized elapsed flash time, clamped to the duration, in seconds.</summary>
    public float ElapsedSeconds { get; }

    /// <summary>Current intensity normalized to [0, 1], including the selected fade curve.</summary>
    public float NormalizedIntensity { get; }

    /// <summary>Selected curve used to calculate the remaining intensity.</summary>
    public FlashFadeCurve FadeCurve { get; }

    /// <summary>Remaining fraction of peak intensity after applying the fade curve.</summary>
    public float FadeFactor { get; }

    /// <summary>White wash opacity, guaranteed to remain in [0, 0.35].</summary>
    public float WashOpacity { get; }

    /// <summary>Opacity for a separate flash symbol, normalized to [0, 1].</summary>
    public float SymbolOpacity { get; }

    /// <summary>Whether the current normalized intensity meets the full-blind threshold.</summary>
    public bool IsFullyBlinded { get; }

    /// <summary>A zero-intensity flash state.</summary>
    public static FlashEffectState None { get; } = new(0f, 0f, 0f, 0f, FlashFadeCurve.Linear);

    /// <summary>
    /// Builds a flash visual state from the detached player snapshot values.
    /// The snapshot alpha is already the current alpha, so it is not faded a second time.
    /// </summary>
    public static FlashEffectState FromPlayerSnapshot(PlayerSnapshot player, FlashFadeCurve fadeCurve = FlashFadeCurve.Linear)
    {
        ArgumentNullException.ThrowIfNull(player);
        SanitizeInputs(player.FlashDurationSeconds, player.FlashElapsedSeconds, player.FlashAlpha, ref fadeCurve,
            out var durationSeconds, out var elapsedSeconds, out var currentAlpha);
        var fadeFactor = GetFadeFactor(durationSeconds, elapsedSeconds, fadeCurve);
        return new FlashEffectState(durationSeconds, elapsedSeconds, currentAlpha, fadeFactor, fadeCurve);
    }

    /// <summary>
    /// Builds a flash visual state from duration, elapsed time, and peak alpha.
    /// Invalid or negative values are treated as zero; elapsed time and alpha are clamped.
    /// </summary>
    public static FlashEffectState Create(
        float durationSeconds,
        float elapsedSeconds,
        float maxAlpha,
        FlashFadeCurve fadeCurve = FlashFadeCurve.Linear)
    {
        SanitizeInputs(durationSeconds, elapsedSeconds, maxAlpha, ref fadeCurve,
            out var sanitizedDuration, out var sanitizedElapsed, out var sanitizedMaxAlpha);
        var fadeFactor = GetFadeFactor(sanitizedDuration, sanitizedElapsed, fadeCurve);
        var intensity = System.Math.Clamp(sanitizedMaxAlpha * fadeFactor, 0f, 1f);

        return new FlashEffectState(sanitizedDuration, sanitizedElapsed, intensity, fadeFactor, fadeCurve);
    }

    private static void SanitizeInputs(
        float durationSeconds,
        float elapsedSeconds,
        float alpha,
        ref FlashFadeCurve fadeCurve,
        out float sanitizedDuration,
        out float sanitizedElapsed,
        out float sanitizedAlpha)
    {
        sanitizedDuration = IsFinitePositive(durationSeconds) ? durationSeconds : 0f;
        sanitizedElapsed = IsFiniteNonNegative(elapsedSeconds) ? elapsedSeconds : 0f;
        sanitizedElapsed = System.Math.Min(sanitizedElapsed, sanitizedDuration);
        sanitizedAlpha = IsFinite(alpha) ? System.Math.Clamp(alpha, 0f, 1f) : 0f;

        if (!Enum.IsDefined(fadeCurve))
        {
            fadeCurve = FlashFadeCurve.Linear;
        }
    }

    private static float GetFadeFactor(float durationSeconds, float elapsedSeconds, FlashFadeCurve fadeCurve)
    {
        var progress = durationSeconds <= 0f ? 1f : elapsedSeconds / durationSeconds;
        var remaining = 1f - progress;
        return fadeCurve switch
        {
            FlashFadeCurve.SmoothStep => remaining * remaining * (3f - (2f * remaining)),
            FlashFadeCurve.EaseOutQuadratic => 1f - ((1f - remaining) * (1f - remaining)),
            _ => remaining
        };
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static bool IsFinitePositive(float value) => IsFinite(value) && value > 0f;

    private static bool IsFiniteNonNegative(float value) => IsFinite(value) && value >= 0f;
}
