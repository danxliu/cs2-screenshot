using System.Numerics;
using ValveResourceFormat;
using ValveResourceFormat.Renderer;
using ValveResourceFormat.Renderer.Entities;
using ValveResourceFormat.Renderer.SceneNodes;
using ValveResourceFormat.ResourceTypes;
using ValveResourceFormat.ResourceTypes.ModelAnimation;

namespace Cs2Shot.Renderer.Scene;

/// <summary>
/// Manages world-space player model nodes in a VRF scene.
/// </summary>
public sealed class WorldPlayerScene : IDisposable
{
    private const string RightHandWeaponAttachment = "weapon_hand_R";
    private static readonly bool DiagEnabled =
        string.Equals(Environment.GetEnvironmentVariable("CS2SHOT_DIAG"), "1", StringComparison.Ordinal);

    private readonly ValveResourceFormat.Renderer.Scene _scene;
    private readonly Dictionary<int, PlayerNodes> _players = [];
    private bool _disposed;

    /// <summary>
    /// Creates a player scene manager for <paramref name="scene"/>.
    /// </summary>
    /// <param name="scene">The scene that owns the player model nodes.</param>
    public WorldPlayerScene(ValveResourceFormat.Renderer.Scene scene)
    {
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
    }

    /// <summary>
    /// Gets the number of players currently managed by this instance.
    /// </summary>
    public int Count => _players.Count;

    /// <summary>
    /// Adds a player or updates its transform and model paths.
    /// </summary>
    /// <param name="playerEntityId">The player's entity identifier.</param>
    /// <param name="modelPath">The character model resource path.</param>
    /// <param name="transform">The character's world transform in VRF matrix conventions, with translation at the player's feet/origin.</param>
    /// <param name="weaponModelPath">An optional weapon model resource path.</param>
    /// <param name="visible">Whether the player models should be rendered.</param>
    /// <param name="onWarning">Optional callback invoked when a non-fatal warning occurs (e.g. weapon load/attachment failure).</param>
    /// <param name="animationClipPath">Optional AnimGraph2 clip path (<c>.vnmclip</c>) to apply to the character.</param>
    public void Upsert(
        int playerEntityId,
        string modelPath,
        Matrix4x4 transform,
        string? weaponModelPath = null,
        bool visible = true,
        Action<string>? onWarning = null,
        string? animationClipPath = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        var effectiveWeaponModelPath = string.IsNullOrWhiteSpace(weaponModelPath) ? null : weaponModelPath;
        var effectiveAnimationClipPath = string.IsNullOrWhiteSpace(animationClipPath) ? null : animationClipPath;

        if (_players.TryGetValue(playerEntityId, out var current)
            && PathsMatch(current.ModelPath, modelPath)
            && PathsMatch(current.WeaponModelPath, effectiveWeaponModelPath)
            && PathsMatch(current.AnimationClipPath, effectiveAnimationClipPath))
        {
            current.Character.Transform = transform;
            current.Character.Visible = visible;
            if (current.Weapon is not null)
            {
                current.Weapon.Visible = visible;
            }

            return;
        }

        var character = CreateModelNode(modelPath, transform, visible);
        ApplyAnimation(character, effectiveAnimationClipPath, onWarning);
        character.Transform = transform;
        ModelSceneNode? weapon = null;
        string? resolvedAttachment = null;

        if (effectiveWeaponModelPath is not null)
        {
            ModelSceneNode? candidate = null;
            try
            {
                candidate = CreateModelNode(effectiveWeaponModelPath, transform, visible);
                resolvedAttachment = ResolveRightHandAttachment(character);
                if (resolvedAttachment is null)
                {
                    var attachmentKeys = character.Attachments.Count > 0
                        ? string.Join(", ", character.Attachments.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
                        : "<none>";
                    var handOrWeaponBones = character.AnimationController.Skeleton.Bones
                        .Select(b => b.Name)
                        .Where(n => n.Contains("weapon", StringComparison.OrdinalIgnoreCase)
                                 || n.Contains("hand", StringComparison.OrdinalIgnoreCase))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
                    var boneSummary = string.Join(", ", handOrWeaponBones);
                    throw new InvalidOperationException(
                        $"Player model '{modelPath}' has no '{RightHandWeaponAttachment}' attachment or bone. " +
                        $"Attachments: [{attachmentKeys}]; hand/weapon bones: [{(string.IsNullOrEmpty(boneSummary) ? "<none>" : boneSummary)}].");
                }

                character.AttachNode(candidate, resolvedAttachment);
                weapon = candidate;
                if (DiagEnabled)
                {
                    var attachFrame = character.GetChildFrame(resolvedAttachment);
                    Console.Error.WriteLine(
                        $"[cs2shot] World weapon attached: player={playerEntityId} model='{modelPath}' weapon='{effectiveWeaponModelPath}' " +
                        $"attachment='{resolvedAttachment}' visible={weapon.Visible} meshes={weapon.RenderableMeshes.Count} " +
                        $"attachPos={attachFrame.Translation} weaponPos={weapon.Transform.Translation}");
                }
            }
            catch (Exception ex)
            {
                candidate?.Delete();
                var warning = $"Could not load/attach world weapon '{effectiveWeaponModelPath}' on '{modelPath}': {ex.GetType().Name}: {ex.Message}";
                onWarning?.Invoke(warning);
                if (DiagEnabled)
                {
                    Console.Error.WriteLine($"[cs2shot] {warning}");
                }
            }
        }

        try
        {
            _scene.Add(character, dynamic: true);
            if (weapon is not null)
            {
                _scene.Add(weapon, dynamic: true);
            }
        }
        catch
        {
            if (weapon is not null)
            {
                _scene.Remove(weapon, dynamic: true);
                weapon.Delete();
            }

            _scene.Remove(character, dynamic: true);
            character.Delete();
            throw;
        }

        if (current is not null)
        {
            RemoveNodes(current);
        }

        _players[playerEntityId] = new PlayerNodes(
            modelPath,
            effectiveWeaponModelPath,
            effectiveAnimationClipPath,
            character,
            weapon,
            resolvedAttachment);
    }

    internal IReadOnlyList<(int EntityId, string ModelPath, ModelSceneNode Character, ModelSceneNode? Weapon, string? AttachmentName)> GetDiagnosticSnapshots() =>
        _players.Select(kvp => (kvp.Key, kvp.Value.ModelPath, kvp.Value.Character, kvp.Value.Weapon, kvp.Value.AttachmentName)).ToArray();

    /// <summary>Removes managed players whose entity identifiers are not in <paramref name="activeEntityIds"/>.</summary>
    public void RemoveMissing(ISet<int> activeEntityIds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        foreach (var entityId in _players.Keys.Where(id => !activeEntityIds.Contains(id)).ToArray())
        {
            Remove(entityId);
        }
    }

    /// <summary>
    /// Removes the player with the given entity identifier, if present.
    /// </summary>
    /// <param name="playerEntityId">The player's entity identifier.</param>
    /// <returns><see langword="true"/> when a player was removed.</returns>
    public bool Remove(int playerEntityId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_players.Remove(playerEntityId, out var player))
        {
            return false;
        }

        RemoveNodes(player);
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
        foreach (var player in _players.Values)
        {
            RemoveNodes(player);
        }

        _players.Clear();
    }

    private ModelSceneNode CreateModelNode(string modelPath, Matrix4x4 transform, bool visible)
    {
        var resourcePath = StripCompiledSuffix(modelPath);
        if (_scene.RendererContext.FileLoader.LoadFileCompiled(resourcePath)?.DataBlock is not Model model)
        {
            throw new InvalidOperationException($"Could not load player model '{modelPath}'.");
        }

        var node = new ModelSceneNode(_scene, model, isWorldPreview: true)
        {
            Transform = transform,
            Visible = visible,
            Flags = ObjectTypeFlags.None,
            RenderPasses = CustomRenderPasses.Default,
        };

        return node;
    }

    private void ApplyAnimation(ModelSceneNode character, string? animationClipPath, Action<string>? onWarning)
    {
        if (animationClipPath is not null)
        {
            var animPath = StripCompiledSuffix(animationClipPath);
            try
            {
                var animRes = _scene.RendererContext.FileLoader.LoadFileCompiled(animPath);
                if (animRes?.DataBlock is ValveResourceFormat.ResourceTypes.ModelAnimation2.AnimationClip clip)
                {
                    character.LoadAnimationClip(clip);
                    character.SetAnimationByName(clip.Name, 0f, true);
                    character.AnimationController.Looping = true;
                    character.AnimationController.IsPaused = false;
                    return;
                }

                onWarning?.Invoke($"World player animation clip '{animPath}' not found or unsupported format; falling back to embedded animation.");
            }
            catch (Exception ex)
            {
                onWarning?.Invoke($"Could not load world player animation clip '{animPath}': {ex.GetType().Name}: {ex.Message}; falling back to embedded animation.");
            }
        }

        StartEmbeddedAnimation(character);
    }

    private static void StartEmbeddedAnimation(ModelSceneNode character)
    {
        var animations = character.Animations;
        if (animations.Count == 0)
        {
            return;
        }

        var animation = animations.FirstOrDefault(animation =>
            animation.Key.Contains("idle", StringComparison.OrdinalIgnoreCase)
            || animation.Key.Contains("idle_", StringComparison.OrdinalIgnoreCase)
            || animation.Key.Contains("ref", StringComparison.OrdinalIgnoreCase)
            || animation.Key.Contains("neutral", StringComparison.OrdinalIgnoreCase)
            || animation.Key.Contains("run", StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(animation.Key))
        {
            animation = animations.First();
        }

        character.SetAnimationByName(animation.Key, 0f, true);
        character.AnimationController.Looping = true;
        character.AnimationController.IsPaused = false;
    }

    private void RemoveNodes(PlayerNodes player)
    {
        if (player.Weapon is not null)
        {
            _scene.Remove(player.Weapon, dynamic: true);
            player.Weapon.Delete();
        }

        _scene.Remove(player.Character, dynamic: true);
        player.Character.Delete();
    }

    private static string? ResolveRightHandAttachment(ModelSceneNode character)
    {
        foreach (var key in character.Attachments.Keys)
        {
            if (string.Equals(key, RightHandWeaponAttachment, StringComparison.OrdinalIgnoreCase))
            {
                return key;
            }
        }

        if (character.AnimationController.Skeleton.GetBoneIndex(RightHandWeaponAttachment) != -1)
        {
            return RightHandWeaponAttachment;
        }

        foreach (var key in character.Attachments.Keys)
        {
            if (key.Contains("weapon_hand", StringComparison.OrdinalIgnoreCase)
                && key.EndsWith("_R", StringComparison.OrdinalIgnoreCase))
            {
                return key;
            }
        }

        return null;
    }

    private static string StripCompiledSuffix(string path) =>
        path.EndsWith("_c", StringComparison.OrdinalIgnoreCase) ? path[..^2] : path;

    private static bool PathsMatch(string? left, string? right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private sealed record PlayerNodes(
        string ModelPath,
        string? WeaponModelPath,
        string? AnimationClipPath,
        ModelSceneNode Character,
        ModelSceneNode? Weapon,
        string? AttachmentName);
}
