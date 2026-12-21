using System.Numerics;
using System.Text.Json;
using Cs2Shot.Core.Models;
using Cs2Shot.Demo;
using Xunit;

namespace Cs2Shot.Tests;

public sealed class DynamicWorldRenderTests
{
    [Theory]
    [InlineData((ushort)1, "weapon_deagle")]
    [InlineData((ushort)7, "weapon_ak47")]
    [InlineData((ushort)9, "weapon_awp")]
    [InlineData((ushort)40, "weapon_ssg08")]
    [InlineData((ushort)43, "weapon_flashbang")]
    [InlineData((ushort)49, "weapon_c4")]
    [InlineData((ushort)60, "weapon_m4a1_silencer")]
    [InlineData((ushort)64, "weapon_revolver")]
    [InlineData((ushort)500, "weapon_knife")]
    public void ItemDefinitionIndexMapsToNormalizedWeaponName(ushort definitionIndex, string expected)
    {
        Assert.Equal(expected, PlayerStateExtractor.MapWeapon("CCSWeaponUnknown", definitionIndex));
    }

    [Theory]
    [InlineData(" CCSWeaponAK47 ", "weapon_ak47")]
    [InlineData("weapon_knife_karambit", "weapon_knife")]
    [InlineData("unrecognized", "none")]
    public void UnknownItemDefinitionFallsBackToRecognizedServerClass(string serverClass, string expected)
    {
        Assert.Equal(expected, PlayerStateExtractor.MapWeapon(serverClass, ushort.MaxValue));
    }

    [Fact]
    public void KnownItemDefinitionTakesPrecedenceOverServerClassFallback()
    {
        Assert.Equal("weapon_awp", PlayerStateExtractor.MapWeapon("CCSWeaponAK47", 9));
    }

    [Theory]
    [InlineData(0f, true, true, 1f)]
    [InlineData(9f, true, true, 0.5f)]
    [InlineData(18f, true, false, 0f)]
    [InlineData(30f, true, false, 0f)]
    [InlineData(0f, false, false, 0f)]
    public void SmokeActivityAndTimingAreNormalizedToLifetime(float age, bool detonated, bool expectedActive, float expectedDensity)
    {
        var state = SmokeRenderState.FromSnapshot(new SmokeState
        {
            EntityId = 21,
            ServerClass = "CSmokeGrenadeProjectile",
            DetonationPosition = new Vector3(12, -4, 8),
            HasDetonated = detonated,
            AgeSeconds = age
        });

        Assert.Equal(expectedActive, state.IsActive);
        Assert.Equal(expectedDensity, state.TemporalDensity);
        Assert.Equal(age, state.AgeSeconds);
        Assert.Equal(new Vector3(12, -4, 8), state.DetonationPosition);
    }

    [Theory]
    [InlineData(5f, 2f, true, 0.6f)]
    [InlineData(5f, 5f, false, 0f)]
    [InlineData(0f, 0f, false, 0f)]
    [InlineData(-1f, 1f, false, 0f)]
    public void InfernoActivityAndTimingAreNormalized(float lifetime, float age, bool expectedActive, float expectedIntensity)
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
    public void InvalidSmokeTimingIsSanitizedAndExpiredSmokeIsInactive()
    {
        var state = SmokeRenderState.FromSnapshot(new SmokeState
        {
            ServerClass = "CSmokeGrenadeProjectile",
            HasDetonated = true,
            AgeSeconds = float.NaN
        }, lifetimeSeconds: float.PositiveInfinity, radius: float.NaN);

        Assert.Equal(0f, state.AgeSeconds);
        Assert.Equal(0f, state.LifetimeSeconds);
        Assert.Equal(0f, state.Radius);
        Assert.False(state.IsActive);
        Assert.Equal(0f, state.TemporalDensity);
    }

    [Fact]
    public void C4AndDroppedWeaponSnapshotFieldsSurvivePublicContractSerialization()
    {
        var snapshot = new UtilitySnapshot
        {
            PlantedC4 =
            [
                new PlantedC4State
                {
                    EntityId = 77,
                    Position = new Vector3(100, 200, 3),
                    IsTicking = true,
                    HasExploded = false,
                    IsDefused = false,
                    BombSite = 1,
                    BlowGameTimeSeconds = 42.5f,
                    SecondsUntilBlow = 3.25f,
                    AgeSeconds = 35f
                }
            ],
            DroppedWeapons =
            [
                new DroppedWeaponState
                {
                    EntityId = 88,
                    ServerClass = "CCSWeaponAWP",
                    ItemDefinitionIndex = 9,
                    Position = new Vector3(-1, 5, 6),
                    DropServerTick = 1200,
                    DropGameTimeSeconds = 38.5f,
                    AgeSeconds = 4f
                }
            ]
        };

        var jsonOptions = new JsonSerializerOptions { IncludeFields = true };
        var roundTrip = JsonSerializer.Deserialize<UtilitySnapshot>(JsonSerializer.Serialize(snapshot, jsonOptions), jsonOptions)!;
        var bomb = Assert.Single(roundTrip.PlantedC4);
        Assert.Equal(77u, bomb.EntityId);
        Assert.Equal(new Vector3(100, 200, 3), bomb.Position);
        Assert.True(bomb.IsTicking);
        Assert.False(bomb.HasExploded);
        Assert.False(bomb.IsDefused);
        Assert.Equal(1, bomb.BombSite);
        Assert.Equal(42.5f, bomb.BlowGameTimeSeconds);
        Assert.Equal(3.25f, bomb.SecondsUntilBlow);
        Assert.Equal(35f, bomb.AgeSeconds);

        var droppedWeapon = Assert.Single(roundTrip.DroppedWeapons);
        Assert.Equal(88u, droppedWeapon.EntityId);
        Assert.Equal("CCSWeaponAWP", droppedWeapon.ServerClass);
        Assert.Equal((ushort)9, droppedWeapon.ItemDefinitionIndex);
        Assert.Equal(new Vector3(-1, 5, 6), droppedWeapon.Position);
        Assert.Equal(1200u, droppedWeapon.DropServerTick);
        Assert.Equal(38.5f, droppedWeapon.DropGameTimeSeconds);
        Assert.Equal(4f, droppedWeapon.AgeSeconds);
    }
}
