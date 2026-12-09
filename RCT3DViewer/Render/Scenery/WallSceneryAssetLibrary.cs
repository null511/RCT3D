using RCT3D.Render.Terrain;
using System.Collections.ObjectModel;
using System.Numerics;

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
        }

        return new WallSceneryAssetLibrary(assets, parkBoundary);
    }

    private static WallAssetDefinition LoadDefinition(string directory)
    {
        var textures = ExternalMaterialTextures.LoadUnpacked(directory);
        var flatPath = Path.Combine(directory, "flat.glb");
        var diagonalPath = Path.Combine(directory, "diagonal.glb");
        var loader = new SharpGltfModelLoader();
        return new WallAssetDefinition(
            directory,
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

internal sealed record WallAssetDefinition(string Directory, ImportedModelData? Flat, ImportedModelData? Diagonal);
