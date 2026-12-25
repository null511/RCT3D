using RCT3D.Render.Terrain;
using RCT3D.Render.StaticLighting;
using System.Numerics;

namespace RCT3D.Render.Paths;

internal sealed class PathAccessoryAssetLibrary(IReadOnlyDictionary<uint, PathAccessoryModelDefinition> modelsByObjectIdHash)
{
    public bool TryGetModel(uint objectIdHash, out PathAccessoryModelDefinition definition) =>
        modelsByObjectIdHash.TryGetValue(objectIdHash, out definition!);

    public PathAccessoryModel LoadModel(PathAccessoryModelDefinition definition)
    {
        var textures = ExternalMaterialTextures.LoadUnpacked(definition.Directory);
        var model = new SharpGltfModelLoader().Load(definition.ModelPath);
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

        return new PathAccessoryModel(definition.ModelPath, model with { Meshes = meshes });
    }

    public static PathAccessoryAssetLibrary Load(string assetDirectory)
    {
        var pathDirectory = Path.Combine(Path.GetFullPath(assetDirectory), "footpath_item");
        var models = new Dictionary<uint, PathAccessoryModelDefinition>();

        foreach (var directory in Directory.EnumerateDirectories(pathDirectory).OrderBy(path => path, StringComparer.Ordinal)) {
            var modelPath = Path.Combine(directory, "mesh.glb");
            if (!File.Exists(modelPath)) continue;

            var directoryName = Path.GetFileName(directory);
            var separator = directoryName.IndexOf('.');
            if (separator <= 0 || separator == directoryName.Length - 1
                || !directoryName.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-'))
                throw new InvalidDataException($"Path accessory model directory must be named <edition>.<object-name>: '{directoryName}'.");

            var objectId = $"{directoryName[..separator]}.footpath_item.{directoryName[(separator + 1)..]}";
            var hash = TerrainMaterialLibrary.HashObjectId(objectId);
            if (!models.TryAdd(hash, new PathAccessoryModelDefinition(objectId, directory, modelPath)))
                throw new InvalidDataException($"Path accessory object identifier hash collision or duplicate: '{objectId}'.");
        }

        return new PathAccessoryAssetLibrary(models);
    }
}

internal sealed record PathAccessoryModelDefinition(string ObjectId, string Directory, string ModelPath)
{
    public LightMetadata? Light { get; } = LightMetadata.Load(Directory);
}
internal sealed record PathAccessoryModel(string AssetPath, ImportedModelData Data);
