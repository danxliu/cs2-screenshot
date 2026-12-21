using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Cs2Shot.Core.Assets;

public sealed record ResolvedAssetSource
{
    public required string RootDirectory { get; init; }
    public required string MapVpkPath { get; init; }
    public required string Pak01DirVpkPath { get; init; }
    public required string MapName { get; init; }
    public bool IsBundle { get; init; }
}

public static partial class Cs2AssetResolver
{
    internal static string NormalizeMapName(string value)
    {
        var name = value.Trim();
        if (name.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase))
        {
            name = Path.GetFileNameWithoutExtension(name);
        }
        if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(['/', '\\', ':']) >= 0 ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException($"Invalid map name: '{value}'.");
        }
        return name.ToLowerInvariant();
    }

    public static string? AutoDetectCs2Directory()
    {
        var candidates = new List<string>
        {
            @"C:\Program Files (x86)\Steam\steamapps\common\Counter-Strike Global Offensive\game\csgo",
            @"D:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive\game\csgo",
            @"E:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive\game\csgo",
            @"F:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive\game\csgo"
        };

        if (OperatingSystem.IsWindows())
        {
            TryAddSteamRegistryPaths(candidates);
        }

        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(Path.Combine(candidate, "pak01_dir.vpk")))
            {
                return candidate;
            }
        }

        return null;
    }

    public static ResolvedAssetSource Resolve(string mapNameOrPath, string? explicitAssetsPath = null)
    {
        var root = !string.IsNullOrWhiteSpace(explicitAssetsPath)
            ? Path.GetFullPath(explicitAssetsPath)
            : AutoDetectCs2Directory()
              ?? throw new DirectoryNotFoundException(
                  "Could not auto-detect CS2 'game/csgo' directory. Pass --assets <path-to-csgo-or-bundle>.");

        var isBundle = File.Exists(Path.Combine(root, "bundle.json"));
        string mapVpk;
        string mapName;

        if (mapNameOrPath.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase) &&
            (File.Exists(mapNameOrPath) || !string.IsNullOrEmpty(Path.GetDirectoryName(mapNameOrPath))))
        {
            mapVpk = Path.GetFullPath(mapNameOrPath);
            mapName = NormalizeMapName(mapVpk);
        }
        else
        {
            mapName = NormalizeMapName(mapNameOrPath);

            mapVpk = Path.Combine(root, "maps", $"{mapName}.vpk");
        }
        if (!File.Exists(mapVpk))
        {
            throw new FileNotFoundException($"Map VPK not found: '{mapVpk}'.", mapVpk);
        }

        var pak01 = isBundle
            ? Path.Combine(root, "shared", "pak01_dir.vpk")
            : Path.Combine(root, "pak01_dir.vpk");

        if (!File.Exists(pak01))
        {
            // Fallback for extracted directory bundles that store files under shared/ directly.
            if (!isBundle)
            {
                throw new FileNotFoundException($"Missing CS2 asset archive: '{pak01}'.", pak01);
            }
            pak01 = Path.Combine(root, "shared");
            if (!Directory.Exists(pak01))
            {
                throw new DirectoryNotFoundException($"Missing bundle assets: '{pak01}'.");
            }
        }

        return new ResolvedAssetSource
        {
            RootDirectory = root,
            MapVpkPath = mapVpk,
            Pak01DirVpkPath = pak01,
            MapName = mapName,
            IsBundle = isBundle
        };
    }

    public static IReadOnlyList<string> ListMaps(string? explicitAssetsPath = null)
    {
        var root = !string.IsNullOrWhiteSpace(explicitAssetsPath)
            ? Path.GetFullPath(explicitAssetsPath)
            : AutoDetectCs2Directory();

        if (root is null)
        {
            return [];
        }

        var mapsDir = Path.Combine(root, "maps");
        if (!Directory.Exists(mapsDir))
        {
            return [];
        }

        return Directory.EnumerateFiles(mapsDir, "*.vpk")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => !string.IsNullOrEmpty(name))
            .Select(name => name!)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public sealed record BundleManifest
    {
        public int FormatVersion { get; init; } = 1;
        public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
        public required IReadOnlyList<string> Maps { get; init; }
        public int ExtractedFileCount { get; init; }
        public IReadOnlyList<string> MissingReferences { get; init; } = [];
        public long TotalBytes { get; init; }
        public bool UsesExtractedSharedTree { get; init; } = true;
    }

    public static BundleManifest? TryReadManifest(string bundleDir)
    {
        if (string.IsNullOrWhiteSpace(bundleDir)) return null;
        try
        {
            using var stream = File.OpenRead(Path.Combine(bundleDir, "bundle.json"));
            var manifest = JsonSerializer.Deserialize<BundleManifest>(stream);
            return manifest is { Maps.Count: > 0 } && !manifest.Maps.Any(string.IsNullOrWhiteSpace)
                ? manifest
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static void TryAddSteamRegistryPaths(List<string> candidates)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var steamPath = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                            ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;

            if (string.IsNullOrWhiteSpace(steamPath))
            {
                return;
            }

            steamPath = steamPath.Replace('/', Path.DirectorySeparatorChar);
            candidates.Insert(0, Path.Combine(steamPath, "steamapps", "common", "Counter-Strike Global Offensive", "game", "csgo"));

            var vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdfPath))
            {
                return;
            }

            var content = File.ReadAllText(vdfPath);
            foreach (Match match in VdfPathRegex().Matches(content))
            {
                var libPath = match.Groups["path"].Value.Replace(@"\\", @"\");
                candidates.Add(Path.Combine(libPath, "steamapps", "common", "Counter-Strike Global Offensive", "game", "csgo"));
            }
        }
        catch
        {
            // Best-effort auto-detection only.
        }
    }

    [GeneratedRegex("\"path\"\\s+\"(?<path>[^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex VdfPathRegex();
}
