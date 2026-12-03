using RCT3D.Render.Paths.Builders;
using RCT3D.Render.Terrain;

namespace RCT3D.Render.Paths.Meshing;

public sealed class PathMaterialLibrary : IMaterialLibrary
{
    private readonly IReadOnlyDictionary<uint, uint> _railingLayers;

    public int Width { get; }
    public int Height { get; }
    public byte[] ColorPixels { get; }
    public byte[] NormalPixels { get; }
    public byte[] SpecularPixels { get; }
    public uint FallbackLayer {get;}

    public int LayerCount => ColorPixels.Length / (Width * Height * 4);


    private PathMaterialLibrary(int width, int height, byte[] colorPixels, byte[] normalPixels, byte[] specularPixels, IReadOnlyDictionary<uint, uint> railingLayers, uint fallbackLayer)
    {
        Width = width;
        Height = height;
        ColorPixels = colorPixels;
        NormalPixels = normalPixels;
        SpecularPixels = specularPixels;
        FallbackLayer = fallbackLayer;

        _railingLayers = railingLayers;
    }

    public uint GetRailingLayer(uint railingIdHash)
    {
        return _railingLayers.TryGetValue(railingIdHash, out var layer) ? layer : FallbackLayer;
    }

    public bool HasVisibleRailings(uint railingsIdHash)
    {
        return railingsIdHash != 0 && !invisibleRailingIdHashes.Contains(railingsIdHash);
    }

    public static PathMaterialLibrary Load(string textureRoot, string missingTexturePath)
    {
        var railingLayers = new Dictionary<uint, uint>();

        var builder = new MaterialLibraryBuilder();
        
        // missing/fallback image
        var missingTextureFullPath = Path.GetFullPath(missingTexturePath);
        var missingTextureDirectory = Path.GetDirectoryName(missingTextureFullPath)
            ?? throw new InvalidDataException($"Missing texture path has no directory: {missingTexturePath}");

        var fallbackLayer = 0u; //(uint)images.Count;
        builder.AddImage(string.Empty, Path.GetFileName(missingTextureFullPath), missingTextureDirectory, repeatVertically: true);
        if (builder.Width != 64 || builder.Height != 128)
            throw new InvalidDataException($"Path platform textures require a 64x64 fallback image, got {builder.Width}x{builder.Height / 2}.");

        LoadPlatforms(textureRoot, builder, railingLayers);

        var (color, normal, specular) = builder.Build();

        return new PathMaterialLibrary(builder.Width!.Value, builder.Height!.Value, color, normal, specular, railingLayers, fallbackLayer);
    }

    private static void LoadPlatforms(string assetRoot, MaterialLibraryBuilder builder, Dictionary<uint, uint> railingLayers)
    {
        var pathDirectory = Path.Combine(assetRoot, "footpath_railings");
        if (Directory.Exists(pathDirectory)) {
            foreach (var texturePath in Directory.EnumerateFiles(pathDirectory, "*.png").OrderBy(path => path, StringComparer.Ordinal)) {
                var texture = Path.GetFileName(texturePath);
                var name = Path.GetFileNameWithoutExtension(texture);
                if (name == "template" || name.EndsWith("_n", StringComparison.Ordinal) || name.EndsWith("_s", StringComparison.Ordinal))
                    continue;

                var separator = name.IndexOf('.');
                if (separator <= 0 || separator == name.Length - 1)
                    throw new InvalidDataException($"Path platform texture must be named <edition>.<object-name>.png: '{texture}'.");

                var objectId = $"{name[..separator]}.footpath_railings.{name[(separator + 1)..]}";
                builder.AddImage(objectId, texture, pathDirectory, railingLayers);
            }
        }

        if (!railingLayers.ContainsKey(TerrainMaterialLibrary.HashObjectId(BrownBambooPathGeometryBuilder.ObjectId)))
            builder.AddSolidColor(BrownBambooPathGeometryBuilder.ObjectId, 145, 99, 51, railingLayers);

        if (!railingLayers.ContainsKey(TerrainMaterialLibrary.HashObjectId(BlackBambooPathGeometryBuilder.ObjectId)))
            builder.AddSolidColor(BlackBambooPathGeometryBuilder.ObjectId, 38, 32, 25, railingLayers);
    }

    private static readonly HashSet<uint> invisibleRailingIdHashes = [
        TerrainMaterialLibrary.HashObjectId("openrct2.footpath_railings.invisible"),
        TerrainMaterialLibrary.HashObjectId("rct2tt.footpath_railings.circuitboard_invisible")
    ];
}
