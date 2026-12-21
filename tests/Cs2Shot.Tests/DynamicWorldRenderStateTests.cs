using System.Numerics;
using Cs2Shot.Core.Models;
using Xunit;

namespace Cs2Shot.Tests;

public sealed class DynamicWorldRenderStateTests
{
    [Fact]
    public void FromSnapshotMapsProjectilesAndDerivesOrientation()
    {
        var snapshot = new UtilitySnapshot
        {
            InFlightProjectiles =
            [
                new UtilityProjectileState
                {
                    EntityId = 42,
                    ServerClass = "CSmokeGrenadeProjectile",
                    Kind = UtilityKind.Smoke,
                    Position = new Vector3(1, 2, 3),
                    InitialVelocity = new Vector3(10, 0, 0),
                    AgeSeconds = 1.25f,
                    DetonationServerTick = 500,
                    DetonationGameTimeSeconds = 20f
                },
                new UtilityProjectileState
                {
                    EntityId = 43,
                    ServerClass = "unknown",
                    Kind = (UtilityKind)999,
                    Position = Vector3.Zero
                }
            ]
        };

        var result = DynamicWorldRenderState.FromSnapshot(snapshot);

        var smoke = Assert.Single(result.Projectiles, projectile => projectile.EntityId == 42);
        Assert.Equal("weapon_smokegrenade", smoke.ModelItem);
        Assert.Equal(new Vector3(1, 2, 3), smoke.Position);
        Assert.Equal(new Vector3(10, 0, 0), smoke.Velocity);
        Assert.Equal(Vector3.Zero, smoke.Orientation!.Value);
        Assert.Equal(1.25f, smoke.AgeSeconds);
        Assert.Equal((uint)500, smoke.DetonationServerTick);
        Assert.Equal(20f, smoke.DetonationGameTimeSeconds);
        Assert.True(smoke.IsActive);
        Assert.Equal(1f, smoke.Alpha);

        var unknown = Assert.Single(result.Projectiles, projectile => projectile.EntityId == 43);
        Assert.Equal("none", unknown.ModelItem);
        Assert.Null(unknown.Orientation);
        Assert.False(unknown.IsActive);
        Assert.Equal(0f, unknown.Alpha);
    }

    [Theory]
    [InlineData(7, "weapon_ak47")]
    [InlineData(60, "weapon_m4a1_silencer")]
    [InlineData(45, "weapon_smokegrenade")]
    [InlineData(65535, "none")]
    public void DroppedWeaponsResolveKnownDefinitionsSafely(ushort definitionIndex, string expectedItem)
    {
        var result = DynamicWorldRenderState.FromSnapshot(new UtilitySnapshot
        {
            DroppedWeapons =
            [
                new DroppedWeaponState
                {
                    EntityId = 77,
                    ServerClass = "weapon_entity",
                    ItemDefinitionIndex = definitionIndex,
                    Position = new Vector3(float.NaN, 2, 3),
                    AgeSeconds = float.NaN,
                    DropGameTimeSeconds = 10f
                }
            ]
        });

        var weapon = Assert.Single(result.DroppedWeapons);
        Assert.Equal((uint)77, weapon.EntityId);
        Assert.Equal(expectedItem, weapon.ModelItem);
        Assert.Equal(new Vector3(0, 2, 3), weapon.Position);
        Assert.Equal(0f, weapon.AgeSeconds);
        Assert.Equal(10f, weapon.DropGameTimeSeconds);
        Assert.Equal(expectedItem != "none", weapon.IsActive);
        Assert.Equal(expectedItem != "none" ? 1f : 0f, weapon.Alpha);
    }

    [Fact]
    public void PlantedC4CarriesCountdownAndOnlyRendersWhileActive()
    {
        var result = DynamicWorldRenderState.FromSnapshot(new UtilitySnapshot
        {
            PlantedC4 =
            [
                new PlantedC4State
                {
                    EntityId = 8,
                    Position = new Vector3(4, 5, 6),
                    IsTicking = true,
                    BombSite = 1,
                    BlowGameTimeSeconds = 90f,
                    SecondsUntilBlow = 12.5f,
                    AgeSeconds = 35f
                },
                new PlantedC4State { EntityId = 9, IsTicking = true, IsDefused = true }
            ]
        });

        var active = Assert.Single(result.PlantedC4, bomb => bomb.EntityId == 8);
        Assert.Equal("weapon_c4", active.ModelItem);
        Assert.Equal(new Vector3(4, 5, 6), active.Position);
        Assert.Equal(1, active.BombSite);
        Assert.Equal(90f, active.BlowGameTimeSeconds);
        Assert.Equal(12.5f, active.SecondsUntilBlow);
        Assert.Equal(35f, active.AgeSeconds);
        Assert.True(active.IsActive);
        Assert.Equal(1f, active.Alpha);

        var defused = Assert.Single(result.PlantedC4, bomb => bomb.EntityId == 9);
        Assert.False(defused.IsActive);
        Assert.Equal(0f, defused.Alpha);
    }

    [Fact]
    public void PlayerWeaponMappingPrefersActiveInventoryAndFallsBackToDefinition()
    {
        var inventoryWeapon = new PlayerWeaponSnapshot
        {
            ServerClassName = "CCSWeaponAK47",
            Item = "none",
            DefinitionIndex = 7,
            IsActive = true
        };
        Assert.Equal("weapon_ak47", DynamicWorldRenderState.ResolvePlayerWeaponItem(inventoryWeapon));

        var player = new PlayerSnapshot
        {
            Name = "player",
            ActiveWeapon = "weapon_awp",
            Weapons =
            [
                new PlayerWeaponSnapshot
                {
                    ServerClassName = "CCSWeaponGlock",
                    Item = "weapon_glock",
                    IsActive = false
                },
                new PlayerWeaponSnapshot
                {
                    ServerClassName = "CCSWeaponAK47",
                    Item = "weapon_ak47",
                    IsActive = true
                }
            ]
        };
        Assert.Equal("weapon_ak47", DynamicWorldRenderState.ResolveActivePlayerWeaponItem(player));
        Assert.Equal("weapon_awp", DynamicWorldRenderState.ResolveActivePlayerWeaponItem(player with { Weapons = [] }));
        Assert.Equal("none", DynamicWorldRenderState.ResolveActivePlayerWeaponItem(null));
    }
}
