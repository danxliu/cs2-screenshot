using System.Text.Json;
using Cs2Shot.Core.Models;
using ValvePak;
using ValveResourceFormat;
using ValveResourceFormat.Blocks;
using ValveResourceFormat.IO;

namespace Cs2Shot.Core.Assets;

public sealed record BundleResult
{
    public required string OutputDirectory { get; init; }
    public required IReadOnlyList<string> Maps { get; init; }
    public int ExtractedFileCount { get; init; }
    public int MissingReferenceCount { get; init; }
    public long TotalBytes { get; init; }
}

/// <summary>
/// Walks compiled Source 2 RERL dependency graphs starting from requested map VPKs and
/// optional viewmodel/agent assets to produce a standalone, minimal bundle directory
/// that renders without requiring the full CS2 installation.
/// </summary>
public static class AssetBundler
{
    public static BundleResult CreateBundle(
        IReadOnlyList<string> mapNames,
        string outputDirectory,
        string? cs2AssetsPath = null,
        IReadOnlyList<string>? extraResourcePaths = null,
        Action<string>? onProgress = null)
    {
        if (mapNames.Count == 0)
        {
            throw new ArgumentException("At least one map name must be specified.", nameof(mapNames));
        }

        var root = !string.IsNullOrWhiteSpace(cs2AssetsPath)
            ? Path.GetFullPath(cs2AssetsPath)
            : Cs2AssetResolver.AutoDetectCs2Directory()
              ?? throw new DirectoryNotFoundException("Could not auto-detect CS2 'game/csgo' directory.");

        var pakPath = Path.Combine(root, "pak01_dir.vpk");
        if (!File.Exists(pakPath))
        {
            throw new FileNotFoundException($"Could not find '{pakPath}'.", pakPath);
        }

        var outFull = Path.GetFullPath(outputDirectory);
        var outMapsDir = Path.Combine(outFull, "maps");
        var outSharedDir = Path.Combine(outFull, "shared");
        Directory.CreateDirectory(outMapsDir);
        Directory.CreateDirectory(outSharedDir);

        long totalBytes = 0;
        var extractedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visitedResources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        var missingCount = 0;

        using var pak = new Package();
        pak.Read(pakPath);

        using var fileLoader = new GameFileLoader(pak, pakPath);
        var gameInfoPath = Path.Combine(root, "gameinfo.gi");
        if (File.Exists(gameInfoPath))
        {
            fileLoader.FindAndLoadSearchPaths(gameInfoPath);
        }

        var mapPackages = new List<Package>();
        try
        {
            // 1. Copy each map VPK verbatim (+ prefabs) and keep packages open while walking RERL dependencies.
            foreach (var rawMap in mapNames)
            {
                var mapName = rawMap.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileNameWithoutExtension(rawMap)
                    : rawMap.Trim();

                var srcMapVpk = Path.Combine(root, "maps", $"{mapName}.vpk");
                if (!File.Exists(srcMapVpk))
                {
                    throw new FileNotFoundException($"Map VPK not found: '{srcMapVpk}'.", srcMapVpk);
                }

                var dstMapVpk = Path.Combine(outMapsDir, $"{mapName}.vpk");
                onProgress?.Invoke($"Copying map VPK: {mapName}.vpk");
                File.Copy(srcMapVpk, dstMapVpk, overwrite: true);
                totalBytes += new FileInfo(dstMapVpk).Length;

                var mapPkg = new Package();
                mapPkg.Read(srcMapVpk);
                mapPackages.Add(mapPkg);
                fileLoader.AddPackageToSearch(mapPkg);
                SeedPackageEntries(mapPkg, visitedResources, queue);

                // Also copy and seed map prefab VPKs (e.g., 3D skybox)
                var srcPrefabDir = Path.Combine(root, "maps", "prefabs", mapName);
                if (Directory.Exists(srcPrefabDir))
                {
                    var dstPrefabDir = Path.Combine(outMapsDir, "prefabs", mapName);
                    Directory.CreateDirectory(dstPrefabDir);
                    foreach (var f in Directory.EnumerateFiles(srcPrefabDir, "*.vpk"))
                    {
                        var dst = Path.Combine(dstPrefabDir, Path.GetFileName(f));
                        File.Copy(f, dst, overwrite: true);
                        totalBytes += new FileInfo(dst).Length;
                        onProgress?.Invoke($"Copied map prefab VPK: prefabs/{mapName}/{Path.GetFileName(f)}");

                        var prefabPkg = new Package();
                        prefabPkg.Read(f);
                        mapPackages.Add(prefabPkg);
                        fileLoader.AddPackageToSearch(prefabPkg);
                        SeedPackageEntries(prefabPkg, visitedResources, queue);
                    }
                }
            }

            // 2. Seed extra requested resources (e.g., default viewmodels, agents, animations)
            if (extraResourcePaths is not null)
            {
                foreach (var path in extraResourcePaths)
                {
                    var normalized = EnsureCompiledSuffix(NormalizePath(path));
                    if (visitedResources.Add(normalized))
                    {
                        queue.Enqueue(normalized);
                    }
                }
            }

            // Seed common CS2 renderer support textures
            foreach (var common in new[] { "textures/dev/blue_noise_256.vtex_c" })
            {
                if (visitedResources.Add(common))
                {
                    queue.Enqueue(common);
                }
            }

            // 3. Copy essential shader VPK directories (both csgo and sibling core) — tiny compared to 54 GB pak01
            foreach (var shaderVpkName in new[] { "shaders_vulkan_dir.vpk" })
            {
                var srcShader = Path.Combine(root, shaderVpkName);
                if (File.Exists(srcShader))
                {
                    CopyVpkSet(root, shaderVpkName, outSharedDir, ref totalBytes, onProgress);
                }

                var coreDir = Path.GetFullPath(Path.Combine(root, "..", "core"));
                var coreShader = Path.Combine(coreDir, shaderVpkName);
                if (File.Exists(coreShader))
                {
                    var outCoreDir = Path.Combine(outSharedDir, "core");
                    Directory.CreateDirectory(outCoreDir);
                    CopyVpkSet(coreDir, shaderVpkName, outCoreDir, ref totalBytes, onProgress);
                }
            }

            // 4. BFS walk over RERL external reference blocks and extract referenced shared assets
            onProgress?.Invoke($"Walking dependency graph ({queue.Count} seed resources)...");
            while (queue.Count > 0)
            {
                var resPath = queue.Dequeue();

                // Check if this file exists in pak01 (map-local files are already inside maps/<name>.vpk)
                var entry = pak.FindEntry(resPath);
                if (entry is not null && extractedFiles.Add(resPath))
                {
                    pak.ReadEntry(entry, out var bytes);
                    var dstPath = Path.Combine(outSharedDir, resPath.Replace('/', Path.DirectorySeparatorChar));
                    var dstDir = Path.GetDirectoryName(dstPath);
                    if (!string.IsNullOrEmpty(dstDir))
                    {
                        Directory.CreateDirectory(dstDir);
                    }
                    File.WriteAllBytes(dstPath, bytes);
                    totalBytes += bytes.Length;

                    EnqueueReferencesFromBytes(bytes, resPath, visitedResources, queue);
                }
                else if (entry is null)
                {
                    // Read from mounted map/prefab packages (or core pak) to discover transitive references
                    byte[]? bytes = null;
                    foreach (var mp in mapPackages)
                    {
                        var me = mp.FindEntry(resPath);
                        if (me is not null)
                        {
                            mp.ReadEntry(me, out bytes);
                            break;
                        }
                    }

                    if (bytes is null)
                    {
                        // Also check game/core pak01_dir.vpk if present (e.g., dev/blue_noise_256.vtex_c)
                        var corePakPath = Path.GetFullPath(Path.Combine(root, "..", "core", "pak01_dir.vpk"));
                        if (File.Exists(corePakPath))
                        {
                            using var stream = fileLoader.GetFileStream(resPath);
                            if (stream is not null)
                            {
                                using var ms = new MemoryStream();
                                stream.CopyTo(ms);
                                bytes = ms.ToArray();
                                if (extractedFiles.Add(resPath))
                                {
                                    var dstPath = Path.Combine(outSharedDir, resPath.Replace('/', Path.DirectorySeparatorChar));
                                    var dstDir = Path.GetDirectoryName(dstPath);
                                    if (!string.IsNullOrEmpty(dstDir)) Directory.CreateDirectory(dstDir);
                                    File.WriteAllBytes(dstPath, bytes);
                                    totalBytes += bytes.Length;
                                }
                            }
                        }
                    }

                    if (bytes is null)
                    {
                        missingCount++;
                        continue;
                    }

                    EnqueueReferencesFromBytes(bytes, resPath, visitedResources, queue);
                }

                if (extractedFiles.Count > 0 && extractedFiles.Count % 1000 == 0)
                {
                    onProgress?.Invoke($"Extracted {extractedFiles.Count} shared files ({totalBytes / (1024.0 * 1024.0):F1} MB), queue={queue.Count}");
                }
            }
        }
        finally
        {
            foreach (var mp in mapPackages)
            {
                mp.Dispose();
            }
        }

        var manifest = new Cs2AssetResolver.BundleManifest
        {
            FormatVersion = 1,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            Maps = mapNames.ToList(),
            ExtractedFileCount = extractedFiles.Count,
            TotalBytes = totalBytes,
            UsesExtractedSharedTree = true
        };

        var manifestPath = Path.Combine(outFull, "bundle.json");
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

        return new BundleResult
        {
            OutputDirectory = outFull,
            Maps = mapNames.ToList(),
            ExtractedFileCount = extractedFiles.Count,
            MissingReferenceCount = missingCount,
            TotalBytes = totalBytes
        };
    }

    private static void SeedPackageEntries(Package pkg, HashSet<string> visited, Queue<string> queue)
    {
        foreach (var (_, entries) in pkg.Entries ?? [])
        {
            foreach (var entry in entries)
            {
                var fullEntryPath = NormalizePath(entry.GetFullPath());
                if (IsCompiledResource(fullEntryPath) && visited.Add(fullEntryPath))
                {
                    queue.Enqueue(fullEntryPath);
                }
            }
        }
    }

    private static void CopyVpkSet(string srcDir, string dirVpkName, string dstDir, ref long totalBytes, Action<string>? onProgress)
    {
        var prefix = dirVpkName.Replace("_dir.vpk", "_", StringComparison.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(srcDir, $"{prefix}*.vpk"))
        {
            var dst = Path.Combine(dstDir, Path.GetFileName(file));
            File.Copy(file, dst, overwrite: true);
            totalBytes += new FileInfo(dst).Length;
        }
        onProgress?.Invoke($"Copied shader archive set: {dirVpkName}");
    }

    private static void EnqueueReferencesFromBytes(
        byte[] bytes,
        string resPath,
        HashSet<string> visited,
        Queue<string> queue)
    {
        if (!IsCompiledResource(resPath))
        {
            return;
        }

        try
        {
            using var resource = new Resource();
            using var ms = new MemoryStream(bytes, writable: false);
            resource.Read(ms);

            if (resource.ExternalReferences is not { ResourceRefInfoList: { } refs })
            {
                return;
            }

            foreach (var r in refs)
            {
                if (string.IsNullOrWhiteSpace(r.Name))
                {
                    continue;
                }

                var child = EnsureCompiledSuffix(NormalizePath(r.Name));
                if (visited.Add(child))
                {
                    queue.Enqueue(child);
                }
            }
        }
        catch
        {
            // Non-standard compiled block or unsupported sub-format — skip gracefully.
        }
    }

    private static string NormalizePath(string path) =>
        path.Replace('\\', '/').TrimStart('/');

    private static bool IsCompiledResource(string path) =>
        path.EndsWith("_c", StringComparison.OrdinalIgnoreCase);

    private static string EnsureCompiledSuffix(string path) =>
        IsCompiledResource(path) ? path : path + "_c";
}
