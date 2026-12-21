using System.Numerics;
using Cs2Shot.Core.Models;
using Cs2Shot.Renderer.Scene;
using Xunit;

namespace Cs2Shot.Tests;

public sealed class InfernoRenderStateTests
{
    [Fact]
    public void OverlappingBurnsHaveNoInteriorOutlineAndUseLocalCoordinates()
    {
        var origin = new Vector3(250, 500, -90);
        var offset = new Vector3(60, 0, 0);
        var state = new InfernoState
        {
            Position = origin,
            BurningPatches =
            [
                new() { PatchIndex = 0, Position = origin, BurnNormal = Vector3.UnitZ },
                new() { PatchIndex = 1, Position = origin + offset, BurnNormal = Vector3.UnitZ },
            ],
        };

        var outline = UtilityScene.BuildOutlineSnapshot(state, null);
        var positions = Assert.IsType<Vector3[]>(outline.AttributeData[("position", "vector")]);
        Assert.NotEmpty(positions);
        Assert.All(positions, point =>
        {
            var nearest = MathF.Min(point.Length(), Vector3.Distance(point, offset));
            Assert.InRange(nearest, 37.99f, 38.01f);
        });
        var fill = UtilityScene.BuildFillSnapshot(state, null);
        var interior = Assert.IsType<Vector3[]>(fill.AttributeData[("position", "vector")]);
        Assert.Contains(interior, point => Vector3.Distance(point, offset * 0.5f) < 10f);
        Assert.All(interior, point => Assert.Equal(0f, point.Z));
    }

    [Fact]
    public void FromInfernoBuildsLinearTeamIndependentEffectAndPreservesPatchGeometry()
    {
        var sourcePatches = new List<InfernoPatchState>
        {
            new()
            {
                InfernoEntityId = 42,
                PatchIndex = 3,
                Position = new Vector3(101.25f, -22f, 4.5f),
                BurnNormal = new Vector3(0.1f, 0.2f, 0.97f)
            }
        };
        var source = new InfernoState
        {
            EntityId = 42,
            Kind = UtilityKind.Incendiary,
            Position = new Vector3(100f, -20f, 0f),
            EffectServerTick = 500,
            LifetimeSeconds = 7f,
            AgeSeconds = 2f,
            BurningPatches = sourcePatches
        };

        var state = InfernoRenderState.FromInferno(source);
        sourcePatches.Clear();

        Assert.Equal(42u, state.EntityId);
        Assert.Equal(UtilityKind.Incendiary, state.Kind);
        Assert.Equal(500u, state.EffectServerTick);
        Assert.Equal(7f, state.LifetimeSeconds);
        Assert.Equal(2f, state.AgeSeconds);
        Assert.Equal(2f / 7f, state.NormalizedAge, precision: 6);
        Assert.True(state.IsActive);
        Assert.Equal(5f / 7f, state.NormalizedIntensity, precision: 6);
        var patch = Assert.Single(state.BurningPatches);
        Assert.Equal(3, patch.PatchIndex);
        Assert.Equal(new Vector3(101.25f, -22f, 4.5f), patch.Position);
        Assert.Equal(new Vector3(0.1f, 0.2f, 0.97f), patch.BurnNormal);
    }

    [Theory]
    [InlineData(0f, 0f, false, 0f)]
    [InlineData(4f, 4f, false, 0f)]
    [InlineData(4f, 6f, false, 0f)]
    [InlineData(4f, 1f, true, 0.75f)]
    public void LifetimeDeterminesActiveStateAndIntensity(
        float lifetime,
        float age,
        bool expectedActive,
        float expectedIntensity)
    {
        var state = InfernoRenderState.FromInferno(new InfernoState
        {
            LifetimeSeconds = lifetime,
            AgeSeconds = age
        });

        Assert.Equal(expectedActive, state.IsActive);
        Assert.Equal(expectedIntensity, state.NormalizedIntensity);
        Assert.InRange(state.NormalizedAge, 0f, 1f);
    }

    [Fact]
    public void InvalidTimingIsSanitizedAndUtilitySnapshotFactoryReturnsReadOnlyList()
    {
        var inferno = new InfernoState
        {
            LifetimeSeconds = float.NaN,
            AgeSeconds = float.PositiveInfinity
        };
        var result = InfernoRenderState.FromUtilitySnapshot(new UtilitySnapshot
        {
            Infernos = new[] { inferno }
        });

        var state = Assert.Single(result);
        Assert.Equal(0f, state.LifetimeSeconds);
        Assert.Equal(0f, state.AgeSeconds);
        Assert.Equal(1f, state.NormalizedAge);
        Assert.False(state.IsActive);
        Assert.Equal(0f, state.NormalizedIntensity);
        Assert.Throws<NotSupportedException>(() => ((IList<InfernoRenderState>)result).Add(state));
    }
}
