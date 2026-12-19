using RCT3D.Render.Terrain;
using System.Numerics;

namespace RCT3D.Render.Scenery;

internal sealed class SmallSceneryAssetLibrary(IReadOnlyDictionary<uint, SmallSceneryModelDefinition> modelsByObjectIdHash)
{
    public bool TryGet(uint objectIdHash, out SmallSceneryModelDefinition definition) =>
        modelsByObjectIdHash.TryGetValue(objectIdHash, out definition!);

    public static SmallSceneryAssetLibrary Index(string assetRoot)
    {
        var sceneryDirectory = Path.Combine(Path.GetFullPath(assetRoot), "scenery_small");
        if (!Directory.Exists(sceneryDirectory))
            throw new DirectoryNotFoundException($"Small scenery asset directory not found: '{sceneryDirectory}'.");

        var models = new Dictionary<uint, SmallSceneryModelDefinition>();
        foreach (var directory in Directory.EnumerateDirectories(sceneryDirectory).OrderBy(path => path, StringComparer.Ordinal)) {
            var modelPath = Path.Combine(directory, "mesh.glb");
            if (!File.Exists(modelPath)) continue;

            var directoryName = Path.GetFileName(directory);
            var separator = directoryName.IndexOf('.');
            if (separator <= 0 || separator == directoryName.Length - 1
                || !directoryName.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-'))
                throw new InvalidDataException($"Small scenery model directory must be named <edition>.<object-name>: '{directoryName}'.");

            var objectId = $"{directoryName[..separator]}.scenery_small.{directoryName[(separator + 1)..]}";
            var hash = TerrainMaterialLibrary.HashObjectId(objectId);
            var metadata = SceneryRenderMetadata.Load(directory);
            if (!models.TryAdd(hash, new SmallSceneryModelDefinition(objectId, directory, modelPath, metadata)))
                throw new InvalidDataException($"Small scenery object identifier hash collision or duplicate: '{objectId}'.");
        }

        return new SmallSceneryAssetLibrary(models);
    }

    public ImportedModelData LoadModel(SmallSceneryModelDefinition definition)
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

        return model with { Meshes = meshes };
    }
}

internal sealed record SmallSceneryModelDefinition(string ObjectId, string Directory, string ModelPath, SceneryRenderMetadata Metadata);
