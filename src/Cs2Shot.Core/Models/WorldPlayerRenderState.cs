using System.Numerics;

namespace Cs2Shot.Core.Models;

/// <summary>
/// Parser-independent render contract for a world player. This contains only detached snapshot
/// values and asset identifiers; it deliberately has no dependency on demo-parser or renderer types.
/// </summary>
public sealed record WorldPlayerRenderState
{
    public const string DefaultCtAgentModelPath = "agents/models/ctm_sas/ctm_sas.vmdl_c";
    public const string DefaultTAgentModelPath = "agents/models/tm_professional/tm_professional_varf3.vmdl_c";

    public required string Name { get; init; }
    public TeamSide Team { get; init; }
    public WorldPlayerTransform Transform { get; init; }
    public float Pitch { get; init; }
    public float Yaw { get; init; }
    public string AgentModelPath { get; init; } = DefaultTAgentModelPath;
    public string SelectedWeapon { get; init; } = "none";
    public bool IsVisible { get; init; } = true;

    /// <summary>
    /// Maps a detached player snapshot into the render contract. Visibility is supplied by the
    /// caller because a snapshot does not contain render-layer or camera-visibility information.
    /// </summary>
    public static WorldPlayerRenderState FromSnapshot(PlayerSnapshot snapshot, bool isVisible = true)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return new WorldPlayerRenderState
        {
            Name = snapshot.Name,
            Team = snapshot.Team,
            Transform = new WorldPlayerTransform(snapshot.Position, snapshot.BodyOrientation),
            Pitch = snapshot.Pitch,
            Yaw = snapshot.Yaw,
            AgentModelPath = ResolveAgentModelPath(snapshot),
            SelectedWeapon = ResolveSelectedWeapon(snapshot),
            IsVisible = isVisible
        };
    }

    private static string ResolveAgentModelPath(PlayerSnapshot snapshot)
    {
        if (!string.IsNullOrWhiteSpace(snapshot.AgentModel))
        {
            return snapshot.AgentModel;
        }

        return snapshot.Team == TeamSide.Ct ? DefaultCtAgentModelPath : DefaultTAgentModelPath;
    }

    private static string ResolveSelectedWeapon(PlayerSnapshot snapshot)
    {
        var activeWeapon = snapshot.Weapons.FirstOrDefault(weapon => weapon.IsActive)?.Item;
        if (!string.IsNullOrWhiteSpace(activeWeapon) &&
            !string.Equals(activeWeapon, "none", StringComparison.OrdinalIgnoreCase))
        {
            return activeWeapon;
        }

        return string.IsNullOrWhiteSpace(snapshot.ActiveWeapon) ? "none" : snapshot.ActiveWeapon;
    }
}

/// <summary>World-space translation and body orientation copied from a player snapshot.</summary>
public readonly record struct WorldPlayerTransform(Vector3 Position, Vector3 BodyOrientation);
