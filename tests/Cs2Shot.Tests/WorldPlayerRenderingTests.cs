using System.Numerics;
using Cs2Shot.Core.Models;
using Xunit;

namespace Cs2Shot.Tests;

public sealed class WorldPlayerRenderingTests
{
    [Fact]
    public void SnapshotMappingPreservesWorldTransformAndPlayerAngles()
    {
        var snapshot = CreatePlayer() with
        {
            Position = new Vector3(12.5f, -8, 96),
            BodyOrientation = new Vector3(0, 135, 0),
            Pitch = -14,
            Yaw = 127
        };

        var state = WorldPlayerRenderState.FromSnapshot(snapshot);

        Assert.Equal(snapshot.Name, state.Name);
        Assert.Equal(snapshot.Team, state.Team);
        Assert.Equal(new WorldPlayerTransform(snapshot.Position, snapshot.BodyOrientation), state.Transform);
        Assert.Equal(snapshot.Pitch, state.Pitch);
        Assert.Equal(snapshot.Yaw, state.Yaw);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void VisibilityIsAnExplicitRenderInput(bool visible)
    {
        var state = WorldPlayerRenderState.FromSnapshot(CreatePlayer(), visible);

        Assert.Equal(visible, state.IsVisible);
    }

    [Theory]
    [InlineData(TeamSide.Ct, WorldPlayerRenderState.DefaultCtAgentModelPath)]
    [InlineData(TeamSide.T, WorldPlayerRenderState.DefaultTAgentModelPath)]
    public void MissingAgentAssetUsesTheTeamsDefault(TeamSide team, string expectedPath)
    {
        var state = WorldPlayerRenderState.FromSnapshot(CreatePlayer() with { Team = team, AgentModel = null });

        Assert.Equal(expectedPath, state.AgentModelPath);
    }

    [Fact]
    public void ExplicitAgentAssetIsPreservedInsteadOfUsingTheFallback()
    {
        const string modelPath = "characters/models/custom/custom_agent.vmdl_c";
        var state = WorldPlayerRenderState.FromSnapshot(CreatePlayer() with { AgentModel = modelPath });

        Assert.Equal(modelPath, state.AgentModelPath);
    }

    [Fact]
    public void PlayerWeaponSelectionPrefersTheInventoryEntryMarkedActive()
    {
        var player = CreatePlayer() with
        {
            ActiveWeapon = "weapon_awp",
            Weapons =
            [
                new PlayerWeaponSnapshot { ServerClassName = "CCSWeaponAK47", Item = "weapon_ak47" },
                new PlayerWeaponSnapshot { ServerClassName = "CCSWeaponM4A1", Item = "weapon_m4a1_silencer", IsActive = true }
            ]
        };

        var state = WorldPlayerRenderState.FromSnapshot(player);

        Assert.Equal("weapon_m4a1_silencer", state.SelectedWeapon);
    }

    [Theory]
    [InlineData("weapon_awp", "weapon_awp")]
    [InlineData("", "none")]
    public void PlayerWeaponSelectionFallsBackToTheSnapshotActiveWeaponWhenInventoryHasNoActiveEntry(
        string activeWeapon,
        string expected)
    {
        var player = CreatePlayer() with
        {
            ActiveWeapon = activeWeapon,
            Weapons = [new PlayerWeaponSnapshot { ServerClassName = "CCSWeaponAK47", Item = "weapon_ak47" }]
        };

        var state = WorldPlayerRenderState.FromSnapshot(player);

        Assert.Equal(expected, state.SelectedWeapon);
    }

    private static PlayerSnapshot CreatePlayer() => new()
    {
        Name = "Player",
        Team = TeamSide.Ct,
        Position = Vector3.Zero,
        ActiveWeapon = "none"
    };
}
