using Cs2Shot.Core.Models;

namespace Cs2Shot.Demo;

public sealed record DemoSummary
{
    public required string MapName { get; init; }
    public float TickRate { get; init; }
    public int TotalTicks { get; init; }
    public required IReadOnlyList<string> Players { get; init; }
}

/// <summary>
/// Abstraction over CS2 demo parsing so DemoFile.Net (in-process C#) can be swapped
/// if a CS2 update temporarily breaks a parser schema.
/// </summary>
public interface IDemoStateProvider
{
    Task<DemoSummary> InspectAsync(string demoPath, CancellationToken ct = default);
    Task<RenderStateSnapshot> ExtractSnapshotAsync(DemoSelector selector, CancellationToken ct = default);
}
