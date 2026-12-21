using System.Numerics;
using Cs2Shot.Core.Models;
using DemoFile;
using DemoFile.Game.Cs;

namespace Cs2Shot.Demo;

/// <summary>
/// Captures utility/world entity state from a live parser. Construct before reading so
/// transient server detonation events are observed as the demo advances.
/// </summary>
internal sealed class UtilityStateExtractor
{
    private readonly CsDemoParser _demo;
    private readonly List<DetonationSample> _detonations = [];

    public UtilityStateExtractor(CsDemoParser demo)
    {
        _demo = demo ?? throw new ArgumentNullException(nameof(demo));
        AttachEventHistory();
    }

    /// <summary>Returns a value-only snapshot at the parser's current demo position.</summary>
    public UtilitySnapshot Capture()
    {
        var demoTick = _demo.CurrentDemoTick.Value;
        var serverTick = _demo.CurrentGameTick.Value;
        var gameTime = _demo.CurrentGameTime.Value;
        var entities = _demo.Entities.ToArray();

        var projectiles = entities
            .OfType<CBaseCSGrenadeProjectile>()
            .Select(projectile => TryGetKind(projectile, out var kind) && projectile.IsLive
                ? new UtilityProjectileState
                {
                    EntityId = projectile.EntityIndex.Value,
                    ServerClass = projectile.ServerClass.Name,
                    Kind = kind,
                    Position = ToVec3(projectile.Origin),
                    InitialPosition = ToVec3(projectile.InitialPosition),
                    InitialVelocity = ToVec3(projectile.InitialVelocity),
                    DetonationServerTick = projectile is CSmokeGrenadeProjectile smoke && smoke.SmokeEffectTickBegin > 0
                        ? (uint)smoke.SmokeEffectTickBegin
                        : projectile.ExplodeEffectTickBegin > 0 ? (uint)projectile.ExplodeEffectTickBegin : null,
                    DetonationGameTimeSeconds = projectile.DetonateTime.Value > 0
                        ? projectile.DetonateTime.Value
                        : null,
                    AgeSeconds = AgeFromGameTime(gameTime, projectile.CreateTime.Value)
                }
                : null)
            .Where(state => state is not null)
            .Cast<UtilityProjectileState>()
            .OrderBy(state => state.EntityId)
            .ToArray();

        var smokes = entities
            .OfType<CSmokeGrenadeProjectile>()
            .Select(smoke =>
            {
                var effectTick = smoke.SmokeEffectTickBegin > 0 ? (uint?)smoke.SmokeEffectTickBegin : null;
                var voxelSize = smoke.VoxelFrameDataSize > 0
                    ? Math.Min(smoke.VoxelFrameDataSize, smoke.VoxelFrameData.Count)
                    : smoke.VoxelFrameData.Count;
                var voxels = smoke.VoxelFrameData.Take(voxelSize).ToArray();
                return new SmokeState
                {
                    EntityId = smoke.EntityIndex.Value,
                    ServerClass = smoke.ServerClass.Name,
                    Position = ToVec3(smoke.Origin),
                    DetonationPosition = smoke.DidSmokeEffect ? ToVec3(smoke.SmokeDetonationPos) : ToVec3(smoke.Origin),
                    HasDetonated = smoke.DidSmokeEffect,
                    EffectServerTick = effectTick,
                    VoxelUpdate = smoke.VoxelUpdate,
                    VoxelData = Array.AsReadOnly(voxels),
                    AgeSeconds = effectTick.HasValue
                        ? AgeFromServerTick(serverTick, effectTick.Value)
                        : AgeFromGameTime(gameTime, smoke.CreateTime.Value)
                };
            })
            .OrderBy(state => state.EntityId)
            .ToArray();

        var infernoRecords = new List<InfernoState>();
        var patches = new List<InfernoPatchState>();
        foreach (var inferno in entities.OfType<CInferno>().OrderBy(entity => entity.EntityIndex.Value))
        {
            var entityPatches = CaptureBurningPatches(inferno).ToArray();
            patches.AddRange(entityPatches);
            var effectTick = inferno.FireEffectTickBegin > 0 ? (uint?)inferno.FireEffectTickBegin : null;
            infernoRecords.Add(new InfernoState
            {
                EntityId = inferno.EntityIndex.Value,
                Position = ToVec3(inferno.Origin),
                Kind = inferno.InfernoType == 1 ? UtilityKind.Incendiary : UtilityKind.Molotov,
                EffectServerTick = effectTick,
                LifetimeSeconds = inferno.FireLifetime,
                AgeSeconds = effectTick.HasValue
                    ? AgeFromServerTick(serverTick, effectTick.Value)
                    : 0,
                BurningPatches = Array.AsReadOnly(entityPatches)
            });
        }

        var droppedWeapons = entities
            .OfType<CCSWeaponBase>()
            .Where(weapon => weapon.OwnerEntity is null)
            .Select(weapon =>
            {
                var dropTick = weapon.DropTick.Value;
                var dropTime = weapon.DroppedAtTime.Value;
                return new DroppedWeaponState
                {
                    EntityId = weapon.EntityIndex.Value,
                    ServerClass = weapon.ServerClass.Name,
                    ItemDefinitionIndex = weapon.EconItem.ItemDefinitionIndex,
                    Position = ToVec3(weapon.Origin),
                    DropServerTick = dropTick > 0 ? dropTick : null,
                    DropGameTimeSeconds = dropTime > 0 ? dropTime : null,
                    AgeSeconds = dropTick > 0
                        ? AgeFromServerTick(serverTick, dropTick)
                        : AgeFromGameTime(gameTime, dropTime)
                };
            })
            .OrderBy(state => state.EntityId)
            .ToArray();

        var plantedC4 = entities
            .OfType<CPlantedC4>()
            .Select(bomb => new PlantedC4State
            {
                EntityId = bomb.EntityIndex.Value,
                Position = ToVec3(bomb.Origin),
                IsTicking = bomb.BombTicking,
                HasExploded = bomb.HasExploded,
                IsDefused = bomb.BombDefused,
                BombSite = bomb.BombSite,
                BlowGameTimeSeconds = bomb.C4Blow.Value,
                SecondsUntilBlow = bomb.BombTicking ? Math.Max(0, bomb.C4Blow.Value - gameTime) : 0,
                AgeSeconds = AgeFromGameTime(gameTime, bomb.CreateTime.Value)
            })
            .OrderBy(state => state.EntityId)
            .ToArray();

        var activeUtility = new List<ActiveUtilityState>();
        activeUtility.AddRange(projectiles.Select(projectile => new ActiveUtilityState
        {
            Kind = projectile.Kind,
            Position = projectile.Position,
            Detonated = false,
            AgeSeconds = projectile.AgeSeconds
        }));
        activeUtility.AddRange(smokes.Where(smoke => smoke.HasDetonated).Select(smoke => new ActiveUtilityState
        {
            Kind = UtilityKind.Smoke,
            Position = smoke.DetonationPosition,
            Detonated = true,
            AgeSeconds = smoke.AgeSeconds
        }));
        activeUtility.AddRange(infernoRecords.Select(inferno => new ActiveUtilityState
        {
            Kind = inferno.Kind,
            Position = inferno.Position,
            Detonated = true,
            AgeSeconds = inferno.AgeSeconds
        }));
        activeUtility.AddRange(plantedC4.Select(bomb => new ActiveUtilityState
        {
            Kind = UtilityKind.PlantedC4,
            Position = bomb.Position,
            Detonated = true,
            AgeSeconds = bomb.AgeSeconds
        }));

        var recentDetonations = _detonations
            .Where(sample => sample.DemoTick <= demoTick)
            .Select(sample => new UtilityDetonationState
            {
                Kind = sample.Kind,
                EntityId = sample.EntityId,
                Position = sample.Position,
                DemoTick = sample.DemoTick,
                ServerTick = sample.ServerTick,
                GameTimeSeconds = sample.GameTimeSeconds,
                AgeSeconds = AgeFromServerTick(serverTick, sample.ServerTick)
            })
            .ToArray();

        return new UtilitySnapshot
        {
            DemoTick = demoTick,
            ServerTick = serverTick,
            GameTimeSeconds = gameTime,
            ActiveUtility = Array.AsReadOnly(activeUtility.ToArray()),
            InFlightProjectiles = Array.AsReadOnly(projectiles),
            Smokes = Array.AsReadOnly(smokes),
            Infernos = Array.AsReadOnly(infernoRecords.ToArray()),
            BurningPatches = Array.AsReadOnly(patches.ToArray()),
            DroppedWeapons = Array.AsReadOnly(droppedWeapons),
            PlantedC4 = Array.AsReadOnly(plantedC4),
            RecentDetonations = Array.AsReadOnly(recentDetonations)
        };
    }

    private IEnumerable<InfernoPatchState> CaptureBurningPatches(CInferno inferno)
    {
        var positions = inferno.FirePositions;
        var burning = inferno.FireIsBurning;
        var normals = inferno.BurnNormal;
        var count = Math.Min(Math.Max(inferno.FireCount, 0), Math.Min(positions.Length, burning.Length));
        for (var index = 0; index < count; index++)
        {
            if (!burning[index])
            {
                continue;
            }

            yield return new InfernoPatchState
            {
                InfernoEntityId = inferno.EntityIndex.Value,
                PatchIndex = index,
                Position = ToVec3(positions[index]),
                BurnNormal = index < normals.Length ? ToVec3(normals[index]) : Vector3.Zero
            };
        }
    }

    private void AttachEventHistory()
    {
        var events = _demo.Source1GameEvents;
        events.HegrenadeDetonate += e => Record(UtilityKind.HeGrenade, e.Entityid, e.X, e.Y, e.Z);
        events.FlashbangDetonate += e => Record(UtilityKind.Flashbang, e.Entityid, e.X, e.Y, e.Z);
        events.SmokegrenadeDetonate += e => Record(UtilityKind.Smoke, e.Entityid, e.X, e.Y, e.Z);
        // DemoFile 0.47.1 does not expose an entity id on MolotovDetonateEvent.
        events.MolotovDetonate += e => Record(UtilityKind.Molotov, -1, e.X, e.Y, e.Z);
        events.DecoyDetonate += e => Record(UtilityKind.Decoy, e.Entityid, e.X, e.Y, e.Z);
        events.InfernoStartburn += e => Record(UtilityKind.Molotov, e.Entityid, e.X, e.Y, e.Z);
    }

    private void Record(UtilityKind kind, int entityId, float x, float y, float z)
    {
        _detonations.Add(new DetonationSample(
            kind,
            entityId,
            new Vector3(x, y, z),
            _demo.CurrentDemoTick.Value,
            _demo.CurrentGameTick.Value,
            _demo.CurrentGameTime.Value));
    }

    private static bool TryGetKind(CBaseCSGrenadeProjectile projectile, out UtilityKind kind)
    {
        var name = projectile.ServerClass.Name;
        if (name.Contains("Smoke", StringComparison.OrdinalIgnoreCase)) kind = UtilityKind.Smoke;
        else if (name.Contains("Molotov", StringComparison.OrdinalIgnoreCase)) kind = projectile is CMolotovProjectile molotov && molotov.IsIncGrenade ? UtilityKind.Incendiary : UtilityKind.Molotov;
        else if (name.Contains("Incendiary", StringComparison.OrdinalIgnoreCase)) kind = UtilityKind.Incendiary;
        else if (name.Contains("Flash", StringComparison.OrdinalIgnoreCase)) kind = UtilityKind.Flashbang;
        else if (name.Contains("HEGrenade", StringComparison.OrdinalIgnoreCase) || name.Contains("HEGrenadeProjectile", StringComparison.OrdinalIgnoreCase)) kind = UtilityKind.HeGrenade;
        else if (name.Contains("Decoy", StringComparison.OrdinalIgnoreCase)) kind = UtilityKind.Decoy;
        else
        {
            kind = default;
            return false;
        }

        return true;
    }

    private static float AgeFromGameTime(float currentGameTime, float startGameTime) =>
        startGameTime > 0 ? Math.Max(0, currentGameTime - startGameTime) : 0;

    private static float AgeFromServerTick(uint currentServerTick, uint startServerTick) =>
        currentServerTick >= startServerTick
            ? (currentServerTick - startServerTick) / (float)CsDemoParser.TickRate
            : 0;

    private static Vector3 ToVec3(DemoFile.Vector vector) => new(vector.X, vector.Y, vector.Z);

    private sealed record DetonationSample(
        UtilityKind Kind,
        int EntityId,
        Vector3 Position,
        int DemoTick,
        uint ServerTick,
        float GameTimeSeconds);
}
