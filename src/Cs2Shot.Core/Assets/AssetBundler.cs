using System.Text.Json;
using ValveKeyValue;
using ValvePak;
using ValveResourceFormat;
using ValveResourceFormat.IO;
using ValveResourceFormat.ResourceTypes;
using ValveResourceFormat.Serialization.KeyValues;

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

        var maps = mapNames.Select(Cs2AssetResolver.NormalizeMapName).Distinct().ToArray();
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
        var missing = new List<string>();

        using var pak = new Package();
        pak.Read(pakPath);

        using var fileLoader = new GameFileLoader(pak, pakPath);
        var gameInfoPath = Path.Combine(root, "gameinfo.gi");
        if (File.Exists(gameInfoPath))
        {
            fileLoader.FindAndLoadSearchPaths(gameInfoPath);
            totalBytes += WriteRendererSettings(gameInfoPath, outSharedDir);
        }

        var mapPackages = new List<Package>();
        try
        {
            // Keep the original packages open while walking their external references.
            foreach (var mapName in maps)
            {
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
            }

            // Seed extra requested resources (e.g., default viewmodels, agents, animations)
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

            // Copy shader archives from both csgo and core.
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

            // Walk external references breadth-first and extract shared assets.
            onProgress?.Invoke($"Walking dependency graph ({queue.Count} seed resources)...");
            var nextProgress = 1000;
            while (queue.Count > 0)
            {
                var resPath = queue.Dequeue();

                // Sky worlds can live in a shared prefab folder or inside their parent VPK.
                if (resPath.StartsWith("maps/", StringComparison.OrdinalIgnoreCase)
                    && resPath.EndsWith(".vmap_c", StringComparison.OrdinalIgnoreCase)
                    && !mapPackages.Any(p => p.FindEntry(resPath) != null))
                {
                    var archive = Path.ChangeExtension(resPath, ".vpk");
                    var (diskPath, outer, _) = fileLoader.FindFile(archive, logNotFound: false);
                    if (diskPath != null)
                    {
                        var destination = Path.Combine(outFull, archive);
                        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                        File.Copy(diskPath, destination, overwrite: true);
                        totalBytes += new FileInfo(destination).Length;
                        onProgress?.Invoke($"Copied map prefab VPK: {archive}");
                    }
                    if ((diskPath != null || outer != null) && fileLoader.TryMountMapPackage(archive)
                        && fileLoader.FindFile(resPath).Package is { } prefab && !mapPackages.Contains(prefab))
                    {
                        mapPackages.Add(prefab);
                        SeedPackageEntries(prefab, visitedResources, queue);
                    }
                }

                // Map and prefab packages already travel with the bundle. Extract other sources once.
                var (file, package, entry) = fileLoader.FindFile(resPath, logNotFound: false);
                byte[] bytes;
                if (entry != null && package != null)
                {
                    package.ReadEntry(entry, out bytes);
                }
                else if (file != null)
                {
                    bytes = File.ReadAllBytes(file);
                }
                else
                {
                    missing.Add(resPath);
                    continue;
                }
                if ((package == null || !mapPackages.Contains(package)) && extractedFiles.Add(resPath))
                {
                    var dstPath = Path.Combine(outSharedDir, resPath);
                    Directory.CreateDirectory(Path.GetDirectoryName(dstPath)!);
                    File.WriteAllBytes(dstPath, bytes);
                    totalBytes += bytes.Length;
                }
                EnqueueReferencesFromBytes(bytes, resPath, visitedResources, queue);

                if (extractedFiles.Count >= nextProgress)
                {
                    nextProgress += 1000;
                    onProgress?.Invoke(FormattableString.Invariant($"Extracted {extractedFiles.Count} shared files ({totalBytes / (1024.0 * 1024.0):F1} MB), queue={queue.Count}"));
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
            Maps = maps,
            ExtractedFileCount = extractedFiles.Count,
            MissingReferences = missing,
            TotalBytes = totalBytes,
            UsesExtractedSharedTree = true
        };

        var manifestPath = Path.Combine(outFull, "bundle.json");
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

        return new BundleResult
        {
            OutputDirectory = outFull,
            Maps = maps,
            ExtractedFileCount = extractedFiles.Count,
            MissingReferenceCount = missing.Count,
            TotalBytes = totalBytes
        };
    }

    private static long WriteRendererSettings(string source, string destination)
    {
        // Preserve CS2 shader selection, exposure and lighting without importing installation search paths.
        using var input = File.OpenRead(source);
        var serializer = KVSerializer.Create(KVSerializationFormat.KeyValues1Text);
        ValveKeyValue.KVObject root = serializer.Deserialize(input);
        var settings = new ValveKeyValue.KVObject();
        foreach (var section in new[] { "game", "Particles", "WorldRenderer", "SceneSystem" })
        {
            if (root.TryGetValue(section, out var value)) settings.Add(section, value);
        }
        if (root.TryGetValue("Engine2", out var engine))
        {
            var render = new ValveKeyValue.KVObject();
            if (engine.TryGetValue("RenderingPipeline", out var pipeline)) render.Add("RenderingPipeline", pipeline);
            if (engine.TryGetValue("MapMaxCoord", out var coord)) render.Add("MapMaxCoord", coord);
            settings.Add("Engine2", render);
        }
        if (root.TryGetValue("FileSystem", out var fs) && fs.TryGetValue("SteamAppId", out var app))
        {
            settings.Add("FileSystem", new ValveKeyValue.KVObject { { "SteamAppId", app } });
        }
        using var output = File.Create(Path.Combine(destination, "gameinfo.gi"));
        serializer.Serialize(output, settings, "GameInfo");
        return output.Length;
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
            using var resource = new Resource { FileName = resPath };
            using var ms = new MemoryStream(bytes, writable: false);
            resource.Read(ms);

            // Some maps store the only sky reference in an entity, outside the RERL block.
            if (resource.DataBlock is EntityLump lump)
            {
                foreach (var entity in lump.GetEntities())
                {
                    if (entity.GetStringProperty("classname") != "skybox_reference" ||
                        entity.GetStringProperty("targetmapname") is not { Length: > 0 } target) continue;

                    var name = NormalizePath(target);
                    if (!name.StartsWith("maps/", StringComparison.OrdinalIgnoreCase)) name = "maps/" + name;
                    var sky = Path.ChangeExtension(name, ".vmap_c");
                    if (visited.Add(sky)) queue.Enqueue(sky);
                }
            }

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

    private static string NormalizePath(string path)
    {
        var relative = path.Replace('\\', '/');
        if (relative.Contains(':') || relative.Split('/').Any(part => part is "" or "." or ".." || part.EndsWith(' ') || part.EndsWith('.')))
        {
            throw new InvalidDataException($"Invalid resource name: '{path}'.");
        }
        return relative;
    }

    private static bool IsCompiledResource(string path) =>
        path.EndsWith("_c", StringComparison.OrdinalIgnoreCase);

    private static string EnsureCompiledSuffix(string path) =>
        IsCompiledResource(path) ? path : path + "_c";
}
