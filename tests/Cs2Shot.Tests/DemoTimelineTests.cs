using Cs2Shot.Core.Models;
using Cs2Shot.Demo;
using Xunit;

namespace Cs2Shot.Tests;

public sealed class DemoTimelineTests
{
    [Fact]
    public void TickAndElapsedTimeSelectorsAreExclusive()
    {
        var selector = new DemoSelector
        {
            Path = "match.dem",
            Tick = 640,
            TimeSeconds = 10
        };

        var exception = Assert.Throws<ArgumentException>(() => DemoTimeline.ValidateSelector(selector));
        Assert.Contains("mutually exclusive", exception.Message);
    }

    [Fact]
    public void RoundTimeRequiresARoundAndAllRangesAreNonNegativeAndFinite()
    {
        Assert.Throws<ArgumentException>(() => DemoTimeline.ValidateSelector(new DemoSelector
        {
            Path = "match.dem",
            RoundTimeSeconds = 5
        }));
        Assert.Throws<ArgumentOutOfRangeException>(() => DemoTimeline.ValidateSelector(new DemoSelector
        {
            Path = "match.dem",
            Round = 0
        }));
        Assert.Throws<ArgumentOutOfRangeException>(() => DemoTimeline.ValidateSelector(new DemoSelector
        {
            Path = "match.dem",
            TimeSeconds = double.PositiveInfinity
        }));
        Assert.Throws<ArgumentOutOfRangeException>(() => DemoTimeline.ValidateSelector(new DemoSelector
        {
            Path = "match.dem",
            Round = 1,
            RoundTimeSeconds = -0.01f
        }));
    }

    [Fact]
    public void TimeOffsetsAreBasedOnDemoTicksAndRoundToTheNearestTick()
    {
        Assert.Equal(1960, DemoTimeline.AddSecondsToTick(1000, 15, 64));
        Assert.Equal(1001, DemoTimeline.AddSecondsToTick(1000, 0.01, 64));
        Assert.Equal(1000, DemoTimeline.AddSecondsToTick(1000, 0, 64));
    }

    [Fact]
    public void SignonTicksDoNotStartTheDemoTimeline()
    {
        Assert.False(DemoTimeline.IsTimelineStartTick(0, null, false));
        Assert.False(DemoTimeline.IsTimelineStartTick(4297, null, true));
        Assert.False(DemoTimeline.IsTimelineStartTick(4301, 4297, true));
        Assert.True(DemoTimeline.IsTimelineStartTick(0, 4303, true));
        Assert.True(DemoTimeline.IsTimelineStartTick(1, null, true));
        Assert.True(DemoTimeline.IsTimelineStartTick(100, 4303, true));
    }

    [Fact]
    public void SelectionUsesTheActualObservedTickWhenUpdatesSkipPastTheRequest()
    {
        Assert.Null(DemoTimeline.ReachedTick(639, 640));
        Assert.Equal(644, DemoTimeline.ReachedTick(644, 640));
        Assert.Equal(640, DemoTimeline.ReachedTick(640, 640));
    }

    [Fact]
    public void RoundTimeMustFallBeforeTheRoundEndTick()
    {
        Assert.True(DemoTimeline.IsInsideRound(1999, 2000));
        Assert.False(DemoTimeline.IsInsideRound(2000, 2000));
        Assert.True(DemoTimeline.IsInsideRound(2000, null));
    }
}
