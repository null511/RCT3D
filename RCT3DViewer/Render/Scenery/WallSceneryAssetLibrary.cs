using RCT3D.Render.Terrain;
using Serilog;
using System.Collections.ObjectModel;
using System.Numerics;
using System.Text.Json;

namespace RCT3D.Render.Scenery;

internal sealed class WallSceneryAssetLibrary
{
    private const string BoundaryAssetDirectoryName = "park_boundary";

    private readonly IReadOnlyDictionary<uint, WallAssetDefinition> assetsByObjectIdHash;

    public WallAssetDefinition? ParkBoundary { get; }


    private WallSceneryAssetLibrary(Dictionary<uint, WallAssetDefinition> assetsByObjectIdHash, WallAssetDefinition? parkBoundary)
    {
        this.assetsByObjectIdHash = new ReadOnlyDictionary<uint, WallAssetDefinition>(assetsByObjectIdHash);
        ParkBoundary = parkBoundary;
    }

    public bool TryGet(uint objectIdHash, out WallAssetDefinition definition) =>
        assetsByObjectIdHash.TryGetValue(objectIdHash, out definition!);

    public static WallSceneryAssetLibrary Load(string assetRoot)
    {
        var wallDirectory = Path.Combine(Path.GetFullPath(assetRoot), "scenery_wall");
        if (!Directory.Exists(wallDirectory))
            throw new DirectoryNotFoundException($"Wall scenery asset directory not found: '{wallDirectory}'.");

        var assets = new Dictionary<uint, WallAssetDefinition>();
        var directAssets = new Dictionary<string, WallAssetDefinition>(StringComparer.Ordinal);
        var identifiersByHash = new Dictionary<uint, string>();
        WallAssetDefinition? parkBoundary = null;

        foreach (var directory in Directory.EnumerateDirectories(wallDirectory).OrderBy(path => path, StringComparer.Ordinal)) {
            var directoryName = Path.GetFileName(directory);
            if (string.Equals(directoryName, BoundaryAssetDirectoryName, StringComparison.OrdinalIgnoreCase)) {
                parkBoundary = LoadDefinition(directory);
                continue;
            }

            var flatPath = Path.Combine(directory, "flat.glb");
            var diagonalPath = Path.Combine(directory, "diagonal.glb");
            var hasFlat = File.Exists(flatPath);
            var hasDiagonal = File.Exists(diagonalPath);
            if (!hasFlat && !hasDiagonal) continue;

            var separator = directoryName.IndexOf('.');
            if (separator <= 0 || separator == directoryName.Length - 1)
                throw new InvalidDataException($"Wall scenery asset directory must be named <edition>.<object-name>: '{directoryName}'.");

            var objectId = $"{directoryName[..separator]}.scenery_wall.{directoryName[(separator + 1)..]}";
            var objectIdHash = TerrainMaterialLibrary.HashObjectId(objectId);
            var definition = LoadDefinition(directory);
            if (!assets.TryAdd(objectIdHash, definition))
                throw new InvalidDataException($"Wall scenery object identifier hash collision or duplicate: '{objectId}'.");

            directAssets.Add(objectId, definition);
            identifiersByHash.Add(objectIdHash, objectId);
        }

        LoadRedirects(wallDirectory, directAssets, identifiersByHash, assets);
        return new WallSceneryAssetLibrary(assets, parkBoundary);
    }

    private static void LoadRedirects(string wallDirectory, IReadOnlyDictionary<string, WallAssetDefinition> directAssets,
        Dictionary<uint, string> identifiersByHash, Dictionary<uint, WallAssetDefinition> assets)
    {
        var configPath = Path.Combine(wallDirectory, "redirect.json");
        if (!File.Exists(configPath)) return;

        JsonDocument document;
        try {
            using var stream = File.OpenRead(configPath);
            document = JsonDocument.Parse(stream);
        }
        catch (JsonException error) {
            throw new InvalidDataException($"Invalid wall scenery redirects '{configPath}': {error.Message}", error);
        }

        using (document) {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Wall scenery redirects must be a JSON object: '{configPath}'.");

            var sourceHashes = new HashSet<uint>();
            foreach (var property in document.RootElement.EnumerateObject()) {
                if (property.Value.ValueKind != JsonValueKind.String)
                    throw new InvalidDataException($"Wall scenery redirect '{property.Name}' must have a string target in '{configPath}'.");

                var sourceId = ParseWallIdentifier(property.Name, configPath);
                var targetId = ParseWallIdentifier(property.Value.GetString()!, configPath);
                var sourceHash = TerrainMaterialLibrary.HashObjectId(sourceId);

                if (!sourceHashes.Add(sourceHash))
                    throw new InvalidDataException($"Duplicate or colliding wall scenery redirect '{sourceId}' in '{configPath}'.");

                if (identifiersByHash.TryGetValue(sourceHash, out var existingId) && existingId != sourceId)
                    throw new InvalidDataException($"Wall scenery redirect '{sourceId}' collides with '{existingId}' in '{configPath}'.");

                identifiersByHash[sourceHash] = sourceId;

                if (!directAssets.TryGetValue(targetId, out var definition)) {
                    Log.Warning("Wall scenery redirect {Source} targets unavailable asset {Target} in {ConfigPath}; keeping original lookup",
                        sourceId, targetId, configPath);
                    continue;
                }

                assets[sourceHash] = definition;
            }
        }
    }

    private static string ParseWallIdentifier(string name, string configPath)
    {
        var parts = name.Split('.');

        if (parts.Length is not (2 or 3)
            || parts.Any(part => part.Length == 0 || part.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_' && c != '-'))
            || (parts.Length == 3 && parts[1] != "scenery_wall"))
            throw new InvalidDataException($"Invalid wall scenery identifier '{name}' in '{configPath}'; expected <edition>.<name> or <edition>.scenery_wall.<name>.");
        
        return parts.Length == 2 ? $"{parts[0]}.scenery_wall.{parts[1]}" : name;
    }

    private static WallAssetDefinition LoadDefinition(string directory)
    {
        var textures = ExternalMaterialTextures.LoadUnpacked(directory);
        var flatPath = Path.Combine(directory, "flat.glb");
        var diagonalPath = Path.Combine(directory, "diagonal.glb");
        var loader = new SharpGltfModelLoader();
        var metadata = SceneryRenderMetadata.Load(directory);

        return new WallAssetDefinition(
            directory,
            metadata,
            File.Exists(flatPath) ? LoadModel(loader, flatPath, textures) : null,
            File.Exists(diagonalPath) ? LoadModel(loader, diagonalPath, textures) : null);
    }

    private static ImportedModelData LoadModel(SharpGltfModelLoader loader, string path,
        (ImportedModelTexture Color, ImportedModelTexture Mask, ImportedModelTexture Normal, ImportedModelTexture Specular) textures)
    {
        var model = loader.Load(path);

        var meshes = model.Meshes.Select(mesh => mesh with {
            Material = mesh.Material with {
                BaseColorFactor = Vector4.One,
                EmissiveFactor = Vector3.Zero,
                BaseColorTexture = textures.Color,
                EmissiveTexture = null,
                NormalTexture = textures.Normal,
                OcclusionTexture = null,
                MetallicRoughnessTexture = textures.Specular,
                DisplacementTexture = null,
                MetallicFactor = 0.0f,
                RoughnessFactor = 1.0f,
                NormalScale = 1.0f,
                OcclusionStrength = 1.0f,
                HasPackedPbrTextures = true,
                RecolourMaskTexture = textures.Mask,
                PreservePackedPbrAlpha = true
            }
        }).ToArray();

        return model with { Meshes = meshes };
    }
}

internal sealed record WallAssetDefinition(string Directory, SceneryRenderMetadata Metadata, ImportedModelData? Flat, ImportedModelData? Diagonal);
