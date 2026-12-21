using Cs2Shot.Core.Models;

namespace Cs2Shot.Cli.Commands;

// Missing options inherit the demo's current weapon, pose and handedness, including zero values.
internal sealed record ViewmodelOverrides
{
    public string? Item { get; init; }
    public TeamSide? Team { get; init; }
    public float? Fov { get; init; }
    public float? OffsetX { get; init; }
    public float? OffsetY { get; init; }
    public float? OffsetZ { get; init; }
    public bool? LeftHand { get; init; }
    public ViewmodelActionState? State { get; init; }
    public int? ZoomLevel { get; init; }
    public WeaponAppearanceSpec? Appearance { get; init; }

    public ViewmodelSpec ApplyTo(ViewmodelSpec original) => original with
    {
        Item = Item ?? original.Item,
        Team = Team ?? original.Team,
        Fov = Fov ?? original.Fov,
        OffsetX = OffsetX ?? original.OffsetX,
        OffsetY = OffsetY ?? original.OffsetY,
        OffsetZ = OffsetZ ?? original.OffsetZ,
        LeftHand = LeftHand ?? original.LeftHand,
        State = State ?? original.State,
        ZoomLevel = ZoomLevel ?? original.ZoomLevel,
        Appearance = Appearance ?? original.Appearance
    };
}
