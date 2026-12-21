using Cs2Shot.Core.Models;
using DemoFile;
using DemoFile.Game.Cs;

namespace Cs2Shot.Demo;

/// <summary>
/// Resolves a demo selector while playing a parser forward exactly once.
/// Call <see cref="ReadToAsync"/> after <see cref="DemoFileReader{TParser}.StartReadingAsync"/>.
/// </summary>
internal sealed class DemoTimeline
{
    private readonly CsDemoParser _demo;
    private bool _hasRead;
    private bool _timelineInitialized;
    private int? _lastObservedDemoTick;
    private int? _activeRound;
    private int? _roundFreezeEndTick;
    private int? _roundEndTick;
    private string _phase = "Unknown";

    public DemoTimeline(CsDemoParser demo)
    {
        _demo = demo ?? throw new ArgumentNullException(nameof(demo));
        _demo.Source1GameEvents.RoundStart += OnRoundStart;
        _demo.Source1GameEvents.RoundFreezeEnd += OnRoundFreezeEnd;
        _demo.Source1GameEvents.RoundEnd += OnRoundEnd;
    }

    /// <summary>The actual demo tick selected (which may skip past a requested tick).</summary>
    public int? RequestedTick { get; private set; }

    /// <summary>The 1-based round number from game rules, or null outside a playable round.</summary>
    public int? RoundNumber { get; private set; }

    /// <summary>Elapsed seconds since freeze time ended, or null outside a playable round.</summary>
    public float? RoundTimeSeconds { get; private set; }

    /// <summary>The game-rules phase at the selected parser tick.</summary>
    public string Phase { get; private set; } = "Unknown";

    public async Task ReadToAsync(
        DemoFileReader<CsDemoParser> reader,
        DemoSelector selector,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(selector);
        if (_hasRead)
        {
            throw new InvalidOperationException("A demo timeline can only be read once.");
        }

        _hasRead = true;
        ValidateSelector(selector);

        var isDefault = selector.Tick is null && selector.Round is null && selector.TimeSeconds is null;
        var requestedTick = selector.Tick ?? (isDefault ? 1000 : (int?)null);
        var timeTargetTick = (int?)null;
        var roundTargetTick = (int?)null;
        var roundTargetStartTick = (int?)null;
        var roundTimeSeconds = selector.RoundTimeSeconds ?? 15.0f;
        var lastTick = (int?)null;

        while (await reader.MoveNextAsync(ct))
        {
            ct.ThrowIfCancellationRequested();
            var currentTick = _demo.CurrentDemoTick.Value;
            var previousTick = _lastObservedDemoTick;
            _lastObservedDemoTick = currentTick;
            if (!_timelineInitialized)
            {
                // Header ticks may be zero and signon packets may carry large ticks. Require
                // initialized server state plus a recording-range tick (or a rollback to it).
                _timelineInitialized = IsTimelineStartTick(currentTick, previousTick, _demo.ServerInfo is not null);
                if (!_timelineInitialized)
                {
                    continue;
                }
            }

            lastTick = currentTick;
            _phase = ReadPhase();

            if (selector.TimeSeconds.HasValue && timeTargetTick is null)
            {
                timeTargetTick = AddSecondsToTick(0, selector.TimeSeconds.Value, CsDemoParser.TickRate);
            }

            if (selector.Round.HasValue && _activeRound == selector.Round.Value && _roundFreezeEndTick.HasValue)
            {
                if (roundTargetStartTick != _roundFreezeEndTick)
                {
                    roundTargetTick = AddSecondsToTick(_roundFreezeEndTick.Value, roundTimeSeconds, CsDemoParser.TickRate);
                    roundTargetStartTick = _roundFreezeEndTick;
                }
                if (_roundEndTick.HasValue && roundTargetTick!.Value >= _roundEndTick.Value)
                {
                    throw RoundTimeSpills(selector.Round.Value, roundTimeSeconds);
                }
            }

            var targetTick = requestedTick ?? timeTargetTick ?? roundTargetTick;
            if (targetTick.HasValue && ReachedTick(currentTick, targetTick.Value) is { } selectedTick)
            {
                if (selector.Round.HasValue)
                {
                    if (_activeRound != selector.Round.Value || !_roundFreezeEndTick.HasValue)
                    {
                        // A target tick reached after a round has ended must not be mistaken for
                        // the requested round's time (for example, when a later round started).
                        if (_roundEndTick.HasValue && roundTargetTick.HasValue && roundTargetTick.Value >= _roundEndTick.Value)
                        {
                            throw RoundTimeSpills(selector.Round.Value, roundTimeSeconds);
                        }

                        continue;
                    }

                    if (_roundEndTick.HasValue && targetTick.Value >= _roundEndTick.Value)
                    {
                        throw RoundTimeSpills(selector.Round.Value, roundTimeSeconds);
                    }
                }

                SetSelectedTick(selectedTick);
                return;
            }
        }

        if (isDefault && lastTick.HasValue)
        {
            // Short or truncated recordings still have a useful final selected state.
            SetSelectedTick(lastTick.Value);
            return;
        }

        if (selector.Round.HasValue)
        {
            throw new InvalidOperationException($"Round {selector.Round.Value} was not found in the demo.");
        }

        if (lastTick.HasValue)
        {
            throw new InvalidOperationException($"Requested demo position at tick {requestedTick ?? timeTargetTick} is beyond the end of the demo.");
        }

        throw new InvalidOperationException("The demo did not contain any readable ticks.");
    }

    internal static void ValidateSelector(DemoSelector selector)
    {
        var positionCount = (selector.Tick.HasValue ? 1 : 0)
                            + (selector.Round.HasValue ? 1 : 0)
                            + (selector.TimeSeconds.HasValue ? 1 : 0);
        if (positionCount > 1)
        {
            throw new ArgumentException("Tick, round, and elapsed time selectors are mutually exclusive.", nameof(selector));
        }

        if (selector.Tick is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(selector), "Tick must be non-negative.");
        }

        if (selector.Round is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(selector), "Round numbers are 1-based and must be positive.");
        }

        if (selector.TimeSeconds is { } time && (!double.IsFinite(time) || time < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(selector), "Elapsed time must be finite and non-negative.");
        }

        if (selector.RoundTimeSeconds is { } roundTime && (!float.IsFinite(roundTime) || roundTime < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(selector), "Round time must be finite and non-negative.");
        }

        if (selector.RoundTimeSeconds.HasValue && !selector.Round.HasValue)
        {
            throw new ArgumentException("Round time can only be used with a round selector.", nameof(selector));
        }
    }

    internal static int AddSecondsToTick(int startingTick, double seconds, float tickRate)
    {
        if (startingTick < 0 || !double.IsFinite(seconds) || seconds < 0 || !float.IsFinite(tickRate) || tickRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), "Tick offsets require a non-negative tick and time and a positive finite tick rate.");
        }

        var offset = Math.Round(seconds * tickRate, MidpointRounding.AwayFromZero);
        if (offset > int.MaxValue - (double)startingTick)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), "The requested time exceeds the supported demo tick range.");
        }

        return startingTick + (int)offset;
    }

    internal static bool IsTimelineStartTick(int currentTick, int? previousTick, bool gameTickInitialized) =>
        gameTickInitialized
        && currentTick >= 0
        && (currentTick <= 64 || (previousTick.HasValue && currentTick < previousTick.Value));

    internal static int? ReachedTick(int actualTick, int targetTick) =>
        actualTick >= targetTick ? actualTick : null;

    internal static bool IsInsideRound(int targetTick, int? roundEndTick) =>
        !roundEndTick.HasValue || targetTick < roundEndTick.Value;

    private void OnRoundStart(object? _)
    {
        var tick = _demo.CurrentDemoTick.Value;
        if (_activeRound.HasValue)
        {
            _roundEndTick ??= tick;
        }

        _activeRound = null;
        _roundFreezeEndTick = null;
    }

    private void OnRoundFreezeEnd(object? _)
    {
        var tick = _demo.CurrentDemoTick.Value;
        var rules = ReadGameRules();
        var phase = rules?.CSGamePhase.ToString() ?? "Unknown";
        _phase = phase;
        if (!IsPlayablePhase(phase) || rules is null)
        {
            _activeRound = null;
            _roundFreezeEndTick = null;
            _roundEndTick = null;
            return;
        }

        // TotalRoundsPlayed is authoritative across warmup/restart events and overtime halves;
        // RoundStart event counts alone include warmups and restarted rounds.
        _activeRound = rules.TotalRoundsPlayed + 1;
        _roundFreezeEndTick = tick;
        _roundEndTick = null;
    }

    private void OnRoundEnd(object? _)
    {
        var tick = _demo.CurrentDemoTick.Value;
        if (_activeRound.HasValue)
        {
            _roundEndTick ??= tick;
        }
    }

    private void SetSelectedTick(int tick)
    {
        RequestedTick = tick;
        Phase = ReadPhase();
        if (_activeRound.HasValue && _roundFreezeEndTick.HasValue && IsInsideRound(tick, _roundEndTick))
        {
            RoundNumber = _activeRound;
            RoundTimeSeconds = Math.Max(0, tick - _roundFreezeEndTick.Value) / CsDemoParser.TickRate;
        }
        else
        {
            RoundNumber = null;
            RoundTimeSeconds = null;
        }
    }

    private string ReadPhase() => ReadGameRules()?.CSGamePhase.ToString() ?? "Unknown";

    private CCSGameRules? ReadGameRules() =>
        _demo.Entities.OfType<CCSGameRulesProxy>().FirstOrDefault()?.GameRules;

    private static bool IsPlayablePhase(string phase) =>
        !phase.Contains("warmup", StringComparison.OrdinalIgnoreCase)
        && !phase.Contains("setup", StringComparison.OrdinalIgnoreCase)
        && !phase.Contains("ended", StringComparison.OrdinalIgnoreCase);

    private static InvalidOperationException RoundTimeSpills(int round, double seconds) =>
        new($"Round {round} ends before {seconds:0.###} seconds of round time elapse.");
}
