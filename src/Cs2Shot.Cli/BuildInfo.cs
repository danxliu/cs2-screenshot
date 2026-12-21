using System.Reflection;

namespace Cs2Shot.Cli;

internal static class BuildInfo
{
    private static string? Metadata(string key) => typeof(BuildInfo).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value;

    public static string Commit { get; } = Metadata("BuildCommit") is { Length: > 0 } sha ? sha : "unknown";
    public static bool? Dirty { get; } = bool.TryParse(Metadata("BuildDirty"), out var dirty) ? dirty : null;
    public static string Label => $"cs2shot · {Commit[..Math.Min(Commit.Length, 12)]}{(Dirty == true ? " (dirty)" : "")}";
}
