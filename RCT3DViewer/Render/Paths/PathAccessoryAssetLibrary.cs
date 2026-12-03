using RCT3D.Render.Terrain;

namespace RCT3D.Render.Paths;

internal sealed class PathAccessoryAssetLibrary(IReadOnlyDictionary<uint, PathAccessoryModelDefinition> modelsByObjectIdHash)
{
    public bool TryGetModel(uint objectIdHash, out PathAccessoryModelDefinition definition) =>
        modelsByObjectIdHash.TryGetValue(objectIdHash, out definition!);

    public PathAccessoryModel LoadModel(PathAccessoryModelDefinition definition)
    {
        var model = new SharpGltfModelLoader().Load(definition.AssetPath);
        return new PathAccessoryModel(definition.AssetPath, model);
    }

    public static PathAccessoryAssetLibrary Load(string assetDirectory)
    {
        var pathDirectory = Path.Combine(Path.GetFullPath(assetDirectory), "footpath_item");
        var models = new Dictionary<uint, PathAccessoryModelDefinition>();

        foreach (var file in Directory.EnumerateFiles(pathDirectory)) {
            var ext = Path.GetExtension(file);
            if (!string.Equals(ext, ".glb", StringComparison.OrdinalIgnoreCase)) continue;

            var fileName = Path.GetFileNameWithoutExtension(file);
            var separator = fileName.IndexOf('.');
            if (separator <= 0 || separator == fileName.Length - 1)
                throw new InvalidDataException($"Path accessory model must be named <edition>.<object-name>.glb: '{fileName}'.");

            var objectId = $"{fileName[..separator]}.footpath_item.{fileName[(separator + 1)..]}";
            var hash = TerrainMaterialLibrary.HashObjectId(objectId);
            if (!models.TryAdd(hash, new PathAccessoryModelDefinition(file)))
                throw new InvalidDataException($"Path accessory object identifier hash collision or duplicate: '{objectId}'.");
        }

        return new PathAccessoryAssetLibrary(models);
    }
}

internal sealed record PathAccessoryModelDefinition(string AssetPath);
internal sealed record PathAccessoryModel(string AssetPath, ImportedModelData Data);
