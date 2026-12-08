using RCT3D.Render.Terrain;
using StbImageSharp;
using System.Numerics;
using System.Text.Json;

namespace RCT3D.Render.Scenery;

internal sealed class VegetationBuilder
{
    private const bool UseUpNormals = true;
    internal static readonly float PixelToWorld = WorldUnits.TileSize * MathF.Sqrt(2.0f) / 64.0f;

    private readonly Dictionary<uint, (string ObjectId, string Path)> texturesByObjectIdHash = new();
    private readonly Dictionary<uint, ImportedModelMesh[]?> builtByObjectIdHash = new();


    public VegetationBuilder(string assetDirectory)
    {
        foreach (var category in new[] { "scenery_small", "scenery_large" }) {
            var textureDirectory = Path.Combine(Path.GetFullPath(assetDirectory), category);
            foreach (var path in Directory.EnumerateFiles(textureDirectory, "*.png")) {
                var name = Path.GetFileNameWithoutExtension(path);
                if (name.EndsWith("_n", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith("_s", StringComparison.OrdinalIgnoreCase))
                    continue;

                var separator = name.IndexOf('.');
                if (separator <= 0 || separator == name.Length - 1)
                    throw new InvalidDataException($"Vegetation texture in '{category}' must be named <edition>.<object-name>.png: '{name}'.");

                var objectId = $"{name[..separator]}.{category}.{name[(separator + 1)..]}";
                var hash = TerrainMaterialLibrary.HashObjectId(objectId);
                if (!texturesByObjectIdHash.TryAdd(hash, (objectId, path)))
                    throw new InvalidDataException($"Vegetation object identifier hash collision or duplicate: '{objectId}'.");
            }
        }
    }

    public bool TryBuild(uint objectIdHash, out ImportedModelMesh[] meshes)
    {
        if (builtByObjectIdHash.TryGetValue(objectIdHash, out var cachedMeshes)) {
            meshes = cachedMeshes ?? [];
            return cachedMeshes is not null;
        }

        if (!texturesByObjectIdHash.TryGetValue(objectIdHash, out var texture)) {
            builtByObjectIdHash.Add(objectIdHash, null);
            meshes = [];
            return false;
        }

        var textures = LoadTexture(texture.Path);
        meshes = [CreateMesh(texture.ObjectId, textures)];

        builtByObjectIdHash.Add(objectIdHash, meshes);
        return true;
    }

    public void ClearCache() => builtByObjectIdHash.Clear();

    private VegetationTexture LoadTexture(string path)
    {
        using var stream = File.OpenRead(path);
        var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        var baseTexture = new ImportedModelTexture(image.Width, image.Height, image.Data);
        var metadataPath = Path.ChangeExtension(path, ".json");
        if (!File.Exists(metadataPath))
            throw new InvalidDataException($"Vegetation atlas '{path}' is missing anchor metadata. Re-export vegetation with AssetExtractor.");
        using var metadata = JsonDocument.Parse(File.ReadAllText(metadataPath));
        var root = metadata.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("panelWidth", out var panelWidth) || panelWidth.ValueKind != JsonValueKind.Number || !panelWidth.TryGetInt32(out var width)
            || !root.TryGetProperty("panelHeight", out var panelHeight) || panelHeight.ValueKind != JsonValueKind.Number || !panelHeight.TryGetInt32(out var height)
            || !root.TryGetProperty("groundAnchorY", out var anchor) || anchor.ValueKind != JsonValueKind.Number || !anchor.TryGetInt32(out var anchorY)
            || width <= 0 || height <= 0 || width != image.Width / 2 || image.Width % 2 != 0
            || height != image.Height || anchorY < 0 || anchorY > height)
            throw new InvalidDataException($"Invalid or mismatched vegetation anchor metadata '{metadataPath}'. Re-export vegetation with AssetExtractor.");

        return new VegetationTexture(baseTexture,
            LoadCompanion(path, image.Width, image.Height, "_n", [128, 128, 255, 255]),
            LoadCompanion(path, image.Width, image.Height, "_s", [255, 0, 0, 0]), anchorY);
    }

    private ImportedModelMesh CreateMesh(string name, VegetationTexture textures)
    {
        if (textures.BaseColor.Width % 2 != 0)
            throw new InvalidDataException($"Vegetation atlas '{name}' must have two equal-width direction panels.");

        var material = new ImportedModelMaterial(
            Vector4.One,
            Vector3.Zero,
            textures.BaseColor,
            null,
            DoubleSided: true,
            NormalTexture: textures.Normal,
            MetallicRoughnessTexture: textures.Specular,
            HasPackedPbrTextures: true);

        var halfWidth = textures.BaseColor.Width * 0.25f * PixelToWorld;
        var height = textures.BaseColor.Height * PixelToWorld;
        var uInset = 0.5f / textures.BaseColor.Width;
        var vInset = 0.5f / textures.BaseColor.Height;
        var northUMin = uInset;
        var northUMax = 0.5f - uInset;
        var westUMin = 0.5f + uInset;
        var westUMax = 1.0f - uInset;
        var vertices = new List<ImportedModelVertex>(16);
        var indices = new List<uint>(24);

        var minY = (textures.GroundAnchorY - textures.BaseColor.Height) * PixelToWorld;
        var maxY = minY + height;

        AddPlane(vertices, indices, [
            new ImportedModelVertex(new Vector3(-halfWidth, minY, 0), -Vector3.UnitZ, new Vector2(northUMin, 1.0f - vInset)),
            new ImportedModelVertex(new Vector3(halfWidth, minY, 0), -Vector3.UnitZ, new Vector2(northUMax, 1.0f - vInset)),
            new ImportedModelVertex(new Vector3(halfWidth, maxY, 0), -Vector3.UnitZ, new Vector2(northUMax, vInset)),
            new ImportedModelVertex(new Vector3(-halfWidth, maxY, 0), -Vector3.UnitZ, new Vector2(northUMin, vInset)),
        ], northUMin, northUMax);

        AddPlane(vertices, indices, [
            new ImportedModelVertex(new Vector3(0, minY, -halfWidth), Vector3.UnitX, new Vector2(westUMin, 1.0f - vInset)),
            new ImportedModelVertex(new Vector3(0, minY, halfWidth), Vector3.UnitX, new Vector2(westUMax, 1.0f - vInset)),
            new ImportedModelVertex(new Vector3(0, maxY, halfWidth), Vector3.UnitX, new Vector2(westUMax, vInset)),
            new ImportedModelVertex(new Vector3(0, maxY, -halfWidth), Vector3.UnitX, new Vector2(westUMin, vInset)),
        ], westUMin, westUMax);

        return new ImportedModelMesh(name, vertices.ToArray(), indices.ToArray(), material);
    }

    private static void AddPlane(List<ImportedModelVertex> vertices, List<uint> indices, ImportedModelVertex[] frontVertices, float uMin, float uMax)
    {
        if (UseUpNormals) {
            for (var i = 0; i < frontVertices.Length; i++)
                frontVertices[i].Normal = Vector3.UnitY;
        }

        var firstVertex = (uint)vertices.Count;
        vertices.AddRange(frontVertices);

        foreach (var frontVertex in frontVertices) {
            var n = UseUpNormals ? Vector3.UnitY : -frontVertex.Normal;
            vertices.Add(new ImportedModelVertex(
                frontVertex.Position,
                n,
                new Vector2(uMin + uMax - frontVertex.TextureCoordinate.X, frontVertex.TextureCoordinate.Y)));
        }

        indices.AddRange([
            firstVertex, firstVertex + 1, firstVertex + 2, firstVertex, firstVertex + 2, firstVertex + 3,
            firstVertex + 6, firstVertex + 5, firstVertex + 4, firstVertex + 7, firstVertex + 6, firstVertex + 4,
        ]);
    }

    private ImportedModelTexture LoadCompanion(string basePath, int width, int height, string suffix, byte[] fallback)
    {
        var companionPath = Path.Combine(Path.GetDirectoryName(basePath)!, Path.GetFileNameWithoutExtension(basePath) + $"{suffix}.png");
        if (!File.Exists(companionPath))
            return CreateSolidTexture(width, height, fallback);

        using var companionStream = File.OpenRead(companionPath);
        var companion = ImageResult.FromStream(companionStream, ColorComponents.RedGreenBlueAlpha);
        if (companion.Width != width || companion.Height != height)
            throw new InvalidDataException($"Vegetation {suffix} texture '{Path.GetFileName(companionPath)}' has dimensions {companion.Width}x{companion.Height}, expected {width}x{height}.");
        
        return new ImportedModelTexture(companion.Width, companion.Height, companion.Data);
    }

    private static ImportedModelTexture CreateSolidTexture(int width, int height, byte[] color)
    {
        var pixels = new byte[checked(width * height * 4)];

        for (var offset = 0; offset < pixels.Length; offset += 4)
            color.CopyTo(pixels, offset);

        return new ImportedModelTexture(width, height, pixels);
    }

    private sealed record VegetationTexture(
        ImportedModelTexture BaseColor,
        ImportedModelTexture Normal,
        ImportedModelTexture Specular,
        int GroundAnchorY);
}
