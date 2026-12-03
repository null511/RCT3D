using System.Text;

namespace RCT3D.Render.Terrain;

public sealed class TerrainMaterialLibrary : IMaterialLibrary
{
    private readonly IReadOnlyDictionary<uint, uint> _surfaceLayersByObjectIdHash;
    private readonly IReadOnlyDictionary<uint, uint> _sidingLayersByObjectIdHash;

    public int Width { get; }
    public int Height { get; }
    public byte[] ColorPixels { get; }
    public byte[] NormalPixels { get; }
    public byte[] SpecularPixels { get; }
    public uint FallbackLayer {get;}

    public int LayerCount => ColorPixels.Length / (Width * Height * 4);


    private TerrainMaterialLibrary(int width, int height, byte[] colorPixels, byte[] normalPixels, byte[] specularPixels, IReadOnlyDictionary<uint, uint> surfaceLayersByObjectIdHash, IReadOnlyDictionary<uint, uint> sidingLayersByObjectIdHash, uint fallbackLayer)
    {
        Width = width;
        Height = height;
        ColorPixels = colorPixels;
        NormalPixels = normalPixels;
        SpecularPixels = specularPixels;
        FallbackLayer = fallbackLayer;

        _surfaceLayersByObjectIdHash = surfaceLayersByObjectIdHash;
        _sidingLayersByObjectIdHash = sidingLayersByObjectIdHash;
    }

    public uint GetSurfaceLayer(uint objectIdHash)
    {
        return _surfaceLayersByObjectIdHash.TryGetValue(objectIdHash, out var layer) ? layer : FallbackLayer;
    }

    public uint GetSidingLayer(uint objectIdHash)
    {
        return _sidingLayersByObjectIdHash.TryGetValue(objectIdHash, out var layer) ? layer : FallbackLayer;
    }

    public static TerrainMaterialLibrary Load(string textureDirectory, string? additionalArrayProperty, string missingTexturePath)
    {
        var surfaceLayers = new Dictionary<uint, uint>();
        var sidingLayers = new Dictionary<uint, uint>();

        var builder = new MaterialLibraryBuilder();

        // missing/fallback image
        var fallbackLayer = 0u; //(uint)images.Count;
        var surfaceDirectory = Path.Combine(textureDirectory, "terrain_surface");
        builder.AddImage(string.Empty, "missing.png", surfaceDirectory);

        LoadObjectMaterials(textureDirectory, "terrain_surface", builder, surfaceLayers);
        LoadObjectMaterials(textureDirectory, "terrain_edge", builder, sidingLayers);

        var (color, normal, specular) = builder.Build();

        return new TerrainMaterialLibrary(builder.Width!.Value, builder.Height!.Value, color, normal, specular, surfaceLayers, sidingLayers, fallbackLayer);
    }

    private static void LoadObjectMaterials(string assetDirectory, string objectCategory, MaterialLibraryBuilder builder, Dictionary<uint, uint> layers)
    {
        var categoryDirectory = Path.Combine(assetDirectory, objectCategory);

        foreach (var texturePath in Directory.EnumerateFiles(categoryDirectory, "*.png").OrderBy(path => path, StringComparer.Ordinal)) {
            var texture = Path.GetFileName(texturePath);
            var textureName = Path.GetFileNameWithoutExtension(texture);
            if (textureName == "missing"
                || textureName.EndsWith("_n", StringComparison.Ordinal)
                || textureName.EndsWith("_s", StringComparison.Ordinal))
                continue;

            var separator = textureName.IndexOf('.');
            if (separator <= 0 || separator == textureName.Length - 1)
                throw new InvalidDataException($"Terrain asset in '{objectCategory}' must be named <edition>.<object-name>.png: '{texture}'.");

            var objectId = $"{textureName[..separator]}.{objectCategory}.{textureName[(separator + 1)..]}";
            builder.AddImage(objectId, texture, categoryDirectory, layers);
        }
    }

    public static uint HashObjectId(string objectId)
    {
        const uint offsetBasis = 2166136261;
        const uint prime = 16777619;

        var hash = offsetBasis;

        foreach (var value in Encoding.UTF8.GetBytes(objectId)) {
            hash ^= value;
            hash *= prime;
        }

        return hash;
    }
}
