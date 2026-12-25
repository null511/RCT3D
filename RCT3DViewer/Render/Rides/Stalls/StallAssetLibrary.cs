using RCT3D.Render.StaticLighting;
using RCT3D.Render.Terrain;
using System.Numerics;

namespace RCT3D.Render.Rides.Stalls;

internal sealed class StallAssetLibrary(IReadOnlyDictionary<uint, StallModelDefinition> modelsByObjectIdHash)
{
    public bool TryGet(uint objectIdHash, out StallModelDefinition definition) =>
        modelsByObjectIdHash.TryGetValue(objectIdHash, out definition!);

    public static StallAssetLibrary Index(string assetRoot)
    {
        var rideDirectory = Path.Combine(Path.GetFullPath(assetRoot), "ride");
        var models = new Dictionary<uint, StallModelDefinition>();
        if (!Directory.Exists(rideDirectory))
            return new StallAssetLibrary(models);

        foreach (var directory in Directory.EnumerateDirectories(rideDirectory).OrderBy(path => path, StringComparer.Ordinal)) {
            var modelPath = Path.Combine(directory, "mesh.glb");
            if (!File.Exists(modelPath)) continue;

            var directoryName = Path.GetFileName(directory);
            var separator = directoryName.IndexOf('.');
            if (separator <= 0 || separator == directoryName.Length - 1
                || !directoryName.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-'))
                throw new InvalidDataException($"Stall model directory must be named <edition>.<object-name>: '{directoryName}'.");

            var objectId = $"{directoryName[..separator]}.ride.{directoryName[(separator + 1)..]}";
            var hash = TerrainMaterialLibrary.HashObjectId(objectId);
            if (hash == 0 || !models.TryAdd(hash, new StallModelDefinition(objectId, directory, modelPath)))
                throw new InvalidDataException($"Stall object identifier hash collision or duplicate: '{objectId}'.");
        }

        return new StallAssetLibrary(models);
    }

    public ImportedModelData LoadModel(StallModelDefinition definition)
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

internal sealed record StallModelDefinition(string ObjectId, string Directory, string ModelPath)
{
    public LightMetadata? Light { get; } = LightMetadata.Load(Directory);
}
