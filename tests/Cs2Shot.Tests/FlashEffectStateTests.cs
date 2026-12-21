using Cs2Shot.Core.Models;
using Xunit;

namespace Cs2Shot.Tests;

public sealed class FlashEffectStateTests
{
    [Fact]
    public void FullIntensityFlashUsesTransparentWashAndSeparateSymbolOpacity()
    {
        var state = FlashEffectState.Create(durationSeconds: 4f, elapsedSeconds: 0f, maxAlpha: 1f);

        Assert.Equal(1f, state.NormalizedIntensity);
        Assert.Equal(FlashEffectState.MaximumWashOpacity, state.WashOpacity);
        Assert.Equal(1f, state.SymbolOpacity);
        Assert.True(state.IsFullyBlinded);
    }

    [Fact]
    public void LinearFadeUsesElapsedDurationAndClampsElapsedTime()
    {
        var halfway = FlashEffectState.Create(durationSeconds: 4f, elapsedSeconds: 2f, maxAlpha: 0.8f);
        var expired = FlashEffectState.Create(durationSeconds: 4f, elapsedSeconds: 10f, maxAlpha: 1f);

        Assert.Equal(2f, halfway.ElapsedSeconds);
        Assert.Equal(0.5f, halfway.FadeFactor);
        Assert.Equal(0.4f, halfway.NormalizedIntensity);
        Assert.Equal(0.4f, halfway.SymbolOpacity);
        Assert.Equal(4f, expired.ElapsedSeconds);
        Assert.Equal(0f, expired.NormalizedIntensity);
        Assert.False(expired.IsFullyBlinded);
    }

    [Fact]
    public void SnapshotFactoryUsesFlashDurationElapsedAndAlpha()
    {
        var player = new PlayerSnapshot
        {
            Name = "Player",
            FlashDurationSeconds = 2f,
            FlashElapsedSeconds = 0.5f,
            FlashAlpha = 0.75f
        };

        var state = FlashEffectState.FromPlayerSnapshot(player);

        Assert.Equal(2f, state.DurationSeconds);
        Assert.Equal(0.5f, state.ElapsedSeconds);
        Assert.Equal(0.75f, state.NormalizedIntensity);
    }

    [Fact]
    public void InvalidInputsAreSanitizedAndNeverCreateAnOpaqueWash()
    {
        var state = FlashEffectState.Create(
            durationSeconds: float.NaN,
            elapsedSeconds: float.PositiveInfinity,
            maxAlpha: float.PositiveInfinity);

        Assert.Equal(0f, state.DurationSeconds);
        Assert.Equal(0f, state.ElapsedSeconds);
        Assert.Equal(0f, state.NormalizedIntensity);
        Assert.InRange(state.WashOpacity, 0f, FlashEffectState.MaximumWashOpacity);
        Assert.Equal(0f, state.SymbolOpacity);
        Assert.False(state.IsFullyBlinded);
    }

    [Fact]
    public void SmoothStepCurveIsAppliedToRemainingFlashTime()
    {
        var state = FlashEffectState.Create(
            durationSeconds: 4f,
            elapsedSeconds: 2f,
            maxAlpha: 1f,
            fadeCurve: FlashFadeCurve.SmoothStep);

        Assert.Equal(0.5f, state.FadeFactor);
        Assert.Equal(0.5f, state.NormalizedIntensity);
        Assert.Equal(FlashFadeCurve.SmoothStep, state.FadeCurve);
    }
}
