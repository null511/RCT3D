using RCT3D.Render.Paths.Builders;
using RCT3D.Render.Terrain;
using RCT3D.Simulation;
using Serilog;
using System.Collections.Concurrent;
using System.Text.Json;

namespace RCT3D.Render.Paths.Meshing;

public sealed class PathMaterialLibrary : IMaterialLibrary
{
    private readonly IReadOnlyDictionary<uint, uint> _layers;
    private readonly IReadOnlyDictionary<uint, (uint Hash, string Identifier)> _overrides;
    private readonly ConcurrentDictionary<uint, byte> _missingMaterials = new();
    private ObjectIdentityCatalog? _identities;

    public int Width { get; }
    public int Height { get; }
    public byte[] ColorPixels { get; }
    public byte[] NormalPixels { get; }
    public byte[] SpecularPixels { get; }
    public uint FallbackLayer {get;}

    public int LayerCount => ColorPixels.Length / (Width * Height * 4);


    private PathMaterialLibrary(int width, int height, byte[] colorPixels, byte[] normalPixels, byte[] specularPixels, IReadOnlyDictionary<uint, uint> layers, IReadOnlyDictionary<uint, (uint Hash, string Identifier)> overrides, uint fallbackLayer)
    {
        Width = width;
        Height = height;
        ColorPixels = colorPixels;
        NormalPixels = normalPixels;
        SpecularPixels = specularPixels;
        FallbackLayer = fallbackLayer;
        _layers = layers;
        _overrides = overrides;
    }

    internal PathMaterialLibrary ForPark(ObjectIdentityCatalog identities) =>
        new(Width, Height, ColorPixels, NormalPixels, SpecularPixels, _layers, _overrides, FallbackLayer) { _identities = identities };

    internal uint ResolveRailingId(uint railingIdHash) =>
        _overrides.TryGetValue(railingIdHash, out var target) ? target.Hash : railingIdHash;

    public uint GetLayer(uint railingIdHash)
    {
        var target = ResolveRailingId(railingIdHash);
        if (_layers.TryGetValue(target, out var layer)) return layer;
        if (railingIdHash != 0 && !invisibleIdHashes.Contains(railingIdHash) && _missingMaterials.TryAdd(railingIdHash, 0)) {
            var source = _identities?.Describe("railing", railingIdHash) ?? $"unknown object (hash {railingIdHash:X8})";
            if (_overrides.TryGetValue(railingIdHash, out var configuredTarget))
                Log.Warning("Missing path structure material for railing {Railing}, override target {Target} (hash {TargetHash:X8}); using fallback", source, configuredTarget.Identifier, target);
            else {
                var name = _identities?.GetAssetName("railing", railingIdHash, "footpath_railings");
                Log.Warning("Missing path structure material for railing {Railing}; expected Assets\\footpath_railings\\{AssetFile}; using fallback",
                    source, name is null ? "<edition>.<object-name>.png" : $"{name}.png");
            }
        }
        return FallbackLayer;
    }

    public bool IsVisible(uint railingsIdHash)
    {
        return railingsIdHash != 0 && !invisibleIdHashes.Contains(railingsIdHash);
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
            throw new InvalidDataException($"Path platform textures require a 64x128 fallback image, got {builder.Width}x{builder.Height / 2}.");

        LoadPlatforms(textureRoot, builder, railingLayers);
        var overrides = LoadOverrides(textureRoot, railingLayers, ref fallbackLayer);

        var (color, normal, specular) = builder.Build();

        return new PathMaterialLibrary(builder.Width!.Value, builder.Height!.Value, color, normal, specular, railingLayers, overrides, fallbackLayer);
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

    private static Dictionary<uint, (uint Hash, string Identifier)> LoadOverrides(string assetRoot, IReadOnlyDictionary<uint, uint> layers, ref uint fallbackLayer)
    {
        var configPath = Path.Combine(assetRoot, "footpath_railings", "config.json");
        var overrides = new Dictionary<uint, (uint Hash, string Identifier)>();
        if (!File.Exists(configPath)) return overrides;

        JsonDocument document;
        try {
            using var stream = File.OpenRead(configPath);
            document = JsonDocument.Parse(stream);
        }
        catch (JsonException error) {
            throw new InvalidDataException($"Invalid path railing configuration '{configPath}': {error.Message}", error);
        }

        using (document) {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Path railing configuration must be a JSON object: '{configPath}'.");

            var sourceIds = new HashSet<uint>();
            var fallbackDefined = false;
            foreach (var property in document.RootElement.EnumerateObject()) {
                if (property.Value.ValueKind != JsonValueKind.String)
                    throw new InvalidDataException($"Path railing mapping '{property.Name}' must have a string target in '{configPath}'.");

                var targetId = ParseRailingId(property.Value.GetString()!, configPath);
                var targetHash = TerrainMaterialLibrary.HashObjectId(targetId);
                if (invisibleIdHashes.Contains(targetHash))
                    throw new InvalidDataException($"Path railing mapping '{property.Name}' targets invisible railing '{targetId}' in '{configPath}'.");

                if (property.Name == "_fallback") {
                    if (fallbackDefined)
                        throw new InvalidDataException($"Duplicate path railing fallback in '{configPath}'.");
                    if (!layers.TryGetValue(targetHash, out var targetLayer))
                        throw new InvalidDataException($"Path railing fallback material '{targetId}' is unavailable in '{configPath}'.");
                    fallbackDefined = true;
                    fallbackLayer = targetLayer;
                    continue;
                }

                if (!layers.ContainsKey(targetHash))
                    Log.Warning("Path railing mapping {Source} targets {Target}, which has no material; using the fallback", property.Name, targetId);

                var sourceId = ParseRailingId(property.Name, configPath);
                var sourceHash = TerrainMaterialLibrary.HashObjectId(sourceId);
                if (invisibleIdHashes.Contains(sourceHash))
                    throw new InvalidDataException($"Invisible path railing '{sourceId}' cannot be remapped in '{configPath}'.");
                if (!sourceIds.Add(sourceHash))
                    throw new InvalidDataException($"Duplicate or colliding path railing mapping '{sourceId}' in '{configPath}'.");
                overrides.Add(sourceHash, (targetHash, targetId));
            }
        }

        return overrides;
    }

    private static string ParseRailingId(string name, string configPath)
    {
        var parts = name.Split('.');
        if (parts.Length < 2 || parts.Any(part => part.Length == 0 || part.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_' && c != '-')))
            throw new InvalidDataException($"Invalid path railing identifier '{name}' in '{configPath}'.");
        return parts.Length == 2 ? $"{parts[0]}.footpath_railings.{parts[1]}" : name;
    }

    private static readonly HashSet<uint> invisibleIdHashes = [
        TerrainMaterialLibrary.HashObjectId("openrct2.footpath_railings.invisible"),
        TerrainMaterialLibrary.HashObjectId("rct2tt.footpath_railings.circuitboard_invisible")
    ];
}
