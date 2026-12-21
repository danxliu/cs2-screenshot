using System.ComponentModel;
using Cs2Shot.Core.Models;
using Spectre.Console.Cli;

namespace Cs2Shot.Cli.Commands;

public abstract class DemoSelectionSettings : CommandSettings
{
    [CommandOption("--tick <TICK>")]
    [Description("Absolute demo tick.")]
    public int? Tick { get; init; }

    [CommandOption("--time <SEC>")]
    [Description("Seconds from the beginning of the recording.")]
    public double? TimeSeconds { get; init; }

    [CommandOption("--round <ROUND>")]
    [Description("One-based match round number.")]
    public int? Round { get; init; }

    [CommandOption("--round-time <SEC>")]
    [Description("Seconds after round freeze-end when using --round (default 15).")]
    public float? RoundTime { get; init; }

    [CommandOption("--player <PLAYER>")]
    [Description("Player name, SteamID64, or zero-based slot.")]
    public string? Player { get; init; }

    internal bool HasSelection => Tick.HasValue || TimeSeconds.HasValue || Round.HasValue ||
                                  RoundTime.HasValue || Player != null;

    internal DemoSelector SelectFrom(string path) => new()
    {
        Path = path,
        Tick = Tick,
        TimeSeconds = TimeSeconds,
        Round = Round,
        RoundTimeSeconds = RoundTime,
        Player = Player
    };
}
