using Cs2Shot.Core.Models;
using ValveResourceFormat.Renderer;

namespace Cs2Shot.Renderer.Scene;

/// <summary>Manages active smoke and inferno effects rendered by <see cref="UtilityEffectPass"/>.</summary>
public sealed class UtilityScene : IDisposable
{
    private readonly Dictionary<uint, SmokeState> _smokes = [];
    private readonly Dictionary<uint, InfernoState> _infernos = [];
    private bool _disposed;

    /// <summary>Creates a utility scene manager for <paramref name="scene"/>.</summary>
    public UtilityScene(ValveResourceFormat.Renderer.Scene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
    }

    internal IReadOnlyCollection<SmokeState> ActiveSmokes => _smokes.Values;

    internal IReadOnlyCollection<InfernoState> ActiveInfernos => _infernos.Values;

    /// <summary>Adds or updates an active smoke effect.</summary>
    public void Upsert(SmokeState smoke)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(smoke);
        _smokes[smoke.EntityId] = smoke;
    }

    /// <summary>Adds or updates an active inferno effect.</summary>
    public void Upsert(InfernoState inferno)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(inferno);
        _infernos[inferno.EntityId] = inferno;
    }

    /// <summary>Removes managed effects whose entity identifiers are not active.</summary>
    public void RemoveMissing(ISet<uint> activeSmokeEntityIds, ISet<uint> activeInfernoEntityIds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(activeSmokeEntityIds);
        ArgumentNullException.ThrowIfNull(activeInfernoEntityIds);

        foreach (var id in _smokes.Keys.Where(id => !activeSmokeEntityIds.Contains(id)).ToArray())
        {
            _smokes.Remove(id);
        }

        foreach (var id in _infernos.Keys.Where(id => !activeInfernoEntityIds.Contains(id)).ToArray())
        {
            _infernos.Remove(id);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _smokes.Clear();
        _infernos.Clear();
    }
}
