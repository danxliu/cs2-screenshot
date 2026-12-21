using System.Numerics;
using Cs2Shot.Core.Abstractions;
using Cs2Shot.Core.Models;
using ValveResourceFormat;
using ValveResourceFormat.Renderer;
using ValveResourceFormat.Renderer.Entities;
using ValveResourceFormat.Renderer.SceneNodes;
using ValveResourceFormat.ResourceTypes;

namespace Cs2Shot.Renderer.Scene;

/// <summary>Manages world-space projectile, dropped-weapon, and planted-C4 model nodes.</summary>
public sealed class DynamicObjectScene : IDisposable
{
    private static readonly IReadOnlyDictionary<ushort, string> ItemNames = new Dictionary<ushort, string>
    {
        [1] = "weapon_deagle", [2] = "weapon_elite", [3] = "weapon_fiveseven", [4] = "weapon_glock",
        [7] = "weapon_ak47", [8] = "weapon_aug", [9] = "weapon_awp", [10] = "weapon_famas",
        [11] = "weapon_g3sg1", [13] = "weapon_galilar", [14] = "weapon_m249", [16] = "weapon_m4a1",
        [17] = "weapon_mac10", [19] = "weapon_p90", [23] = "weapon_mp5sd", [24] = "weapon_ump45",
        [25] = "weapon_xm1014", [26] = "weapon_bizon", [27] = "weapon_mag7", [28] = "weapon_negev",
        [29] = "weapon_sawedoff", [30] = "weapon_tec9", [31] = "weapon_taser", [32] = "weapon_hkp2000",
        [33] = "weapon_mp7", [34] = "weapon_mp9", [35] = "weapon_nova", [36] = "weapon_p250",
        [38] = "weapon_scar20", [39] = "weapon_sg556", [40] = "weapon_ssg08", [41] = "weapon_knife",
        [42] = "weapon_knife", [43] = "weapon_flashbang", [44] = "weapon_hegrenade", [45] = "weapon_smokegrenade",
        [46] = "weapon_molotov", [47] = "weapon_decoy", [48] = "weapon_incgrenade", [49] = "weapon_c4",
        [59] = "weapon_knife", [60] = "weapon_m4a1_silencer", [61] = "weapon_usp_silencer",
        [63] = "weapon_cz75a", [64] = "weapon_revolver",
        [500] = "weapon_knife", [503] = "weapon_knife", [505] = "weapon_knife", [506] = "weapon_knife", [507] = "weapon_knife",
        [508] = "weapon_knife", [509] = "weapon_knife", [512] = "weapon_knife", [514] = "weapon_knife",
        [515] = "weapon_knife", [516] = "weapon_knife", [517] = "weapon_knife", [518] = "weapon_knife",
        [519] = "weapon_knife", [520] = "weapon_knife", [521] = "weapon_knife", [522] = "weapon_knife",
        [523] = "weapon_knife", [525] = "weapon_knife", [526] = "weapon_knife"
    };

    private readonly ValveResourceFormat.Renderer.Scene _scene;
    private readonly IWeaponAppearanceProvider _appearanceProvider;
    private readonly Dictionary<uint, DynamicModel> _objects = [];
    private bool _disposed;

    /// <summary>Creates a dynamic-object manager for <paramref name="scene"/>.</summary>
    public DynamicObjectScene(
        ValveResourceFormat.Renderer.Scene scene,
        IWeaponAppearanceProvider? appearanceProvider = null)
    {
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
        _appearanceProvider = appearanceProvider ?? new DefaultWeaponAppearanceProvider();
    }

    /// <summary>Gets the number of currently managed dynamic models.</summary>
    public int Count => _objects.Count;

    /// <summary>Adds or updates the world model for an in-flight grenade projectile.</summary>
    public void Upsert(UtilityProjectileState projectile, bool visible = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(projectile);

        var item = projectile.Kind switch
        {
            UtilityKind.Smoke => "weapon_smokegrenade",
            UtilityKind.Molotov => "weapon_molotov",
            UtilityKind.Incendiary => "weapon_incgrenade",
            UtilityKind.Flashbang => "weapon_flashbang",
            UtilityKind.HeGrenade => "weapon_hegrenade",
            UtilityKind.Decoy => "weapon_decoy",
            _ => null
        };

        if (item is null)
        {
            Remove(projectile.EntityId);
            return;
        }

        var transform = CreateProjectileTransform(projectile.Position, projectile.InitialVelocity);
        var modelPath = ResolveModelPath(item);
        if (modelPath is null)
        {
            Remove(projectile.EntityId);
            return;
        }

        UpsertModel(projectile.EntityId, modelPath, transform, visible);
    }

    /// <summary>Adds or updates the world model for a dropped weapon.</summary>
    public void Upsert(DroppedWeaponState weapon, bool visible = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(weapon);

        if (!ItemNames.TryGetValue(weapon.ItemDefinitionIndex, out var item))
        {
            Remove(weapon.EntityId);
            return;
        }

        var modelPath = ResolveModelPath(item);
        if (modelPath is null)
        {
            Remove(weapon.EntityId);
            return;
        }

        UpsertModel(weapon.EntityId, modelPath, Matrix4x4.CreateTranslation(weapon.Position), visible);
    }

    /// <summary>Adds or updates the world model for a planted C4 entity.</summary>
    public void Upsert(PlantedC4State bomb, bool visible = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(bomb);

        var modelPath = ResolveModelPath("weapon_c4");
        if (modelPath is null)
        {
            Remove(bomb.EntityId);
            return;
        }

        var transform = Matrix4x4.CreateTranslation(bomb.Position);
        UpsertModel(bomb.EntityId, modelPath, transform, visible && !bomb.HasExploded && !bomb.IsDefused);
    }

    /// <summary>Synchronizes all supported dynamic world objects in a snapshot and removes absent entities.</summary>
    public void Sync(UtilitySnapshot snapshot, bool visible = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(snapshot);

        var activeIds = new HashSet<uint>();
        foreach (var projectile in snapshot.InFlightProjectiles)
        {
            activeIds.Add(projectile.EntityId);
            Upsert(projectile, visible);
        }

        foreach (var weapon in snapshot.DroppedWeapons)
        {
            activeIds.Add(weapon.EntityId);
            Upsert(weapon, visible);
        }

        foreach (var bomb in snapshot.PlantedC4)
        {
            activeIds.Add(bomb.EntityId);
            Upsert(bomb, visible);
        }

        RemoveMissing(activeIds);
    }

    /// <summary>Removes managed objects whose entity identifiers are not active.</summary>
    public void RemoveMissing(ISet<uint> activeEntityIds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(activeEntityIds);

        foreach (var entityId in _objects.Keys.Where(id => !activeEntityIds.Contains(id)).ToArray())
        {
            Remove(entityId);
        }
    }

    /// <summary>Removes the object with the given entity identifier, if present.</summary>
    public bool Remove(uint entityId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_objects.Remove(entityId, out var obj))
        {
            return false;
        }

        _scene.Remove(obj.Node, dynamic: true);
        obj.Node.Delete();
        return true;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var obj in _objects.Values)
        {
            _scene.Remove(obj.Node, dynamic: true);
            obj.Node.Delete();
        }

        _objects.Clear();
    }

    private string? ResolveModelPath(string item)
    {
        try
        {
            return _appearanceProvider.Resolve(new ViewmodelSpec
            {
                Item = item,
                Team = TeamSide.T
            }).WeaponModelPath;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private void UpsertModel(uint entityId, string modelPath, Matrix4x4 transform, bool visible)
    {
        if (_objects.TryGetValue(entityId, out var current)
            && string.Equals(current.ModelPath, modelPath, StringComparison.OrdinalIgnoreCase))
        {
            current.Node.Transform = transform;
            current.Node.Visible = visible;
            return;
        }

        var node = CreateModelNode(modelPath, transform, visible);
        try
        {
            _scene.Add(node, dynamic: true);
        }
        catch
        {
            node.Delete();
            throw;
        }

        if (_objects.Remove(entityId, out current))
        {
            _scene.Remove(current.Node, dynamic: true);
            current.Node.Delete();
        }

        _objects[entityId] = new DynamicModel(modelPath, node);
    }

    private ModelSceneNode CreateModelNode(string modelPath, Matrix4x4 transform, bool visible)
    {
        var resourcePath = modelPath.EndsWith("_c", StringComparison.OrdinalIgnoreCase)
            ? modelPath[..^2]
            : modelPath;
        if (_scene.RendererContext.FileLoader.LoadFileCompiled(resourcePath)?.DataBlock is not Model model)
        {
            throw new InvalidOperationException($"Could not load dynamic world model '{modelPath}'.");
        }

        return new ModelSceneNode(_scene, model, isWorldPreview: true)
        {
            Transform = transform,
            Visible = visible,
            Flags = ObjectTypeFlags.None,
            RenderPasses = CustomRenderPasses.Default,
        };
    }

    private static Matrix4x4 CreateProjectileTransform(Vector3 position, Vector3 velocity)
    {
        var horizontalSpeed = MathF.Sqrt((velocity.X * velocity.X) + (velocity.Y * velocity.Y));
        var yaw = horizontalSpeed > 0.001f ? MathF.Atan2(velocity.Y, velocity.X) : 0f;
        var pitch = velocity.LengthSquared() > 0.001f ? MathF.Atan2(velocity.Z, horizontalSpeed) : 0f;
        return Matrix4x4.CreateFromAxisAngle(Vector3.UnitZ, yaw)
               * Matrix4x4.CreateFromAxisAngle(Vector3.UnitY, -pitch)
               * Matrix4x4.CreateTranslation(position);
    }

    private sealed record DynamicModel(string ModelPath, ModelSceneNode Node);
}
