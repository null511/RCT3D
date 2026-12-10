using RCT3D.Render.Terrain;
using System.Numerics;
using System.Text.Json;

namespace RCT3D.Render.Scenery;

internal sealed class VegetationBuilder
{
    private const bool UseUpNormals = true;
    internal static readonly float PixelToWorld = WorldUnits.TileSize * MathF.Sqrt(2.0f) / 64.0f;

    private readonly Dictionary<uint, VegetationAssets> texturesByObjectIdHash = new();
    private readonly Dictionary<uint, ImportedModelMesh[]?> builtByObjectIdHash = new();


    public VegetationBuilder(string assetDirectory)
    {
        var textureDirectory = Path.Combine(Path.GetFullPath(assetDirectory), "vegetation");
        foreach (var path in Directory.EnumerateFiles(textureDirectory, "*.png")) {
            var name = Path.GetFileNameWithoutExtension(path);
            if (name.EndsWith("_n", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("_s", StringComparison.OrdinalIgnoreCase))
                continue;

            var objectId = ReadVegetationObjectId(path, name);
            var hash = TerrainMaterialLibrary.HashObjectId(objectId);
            if (!texturesByObjectIdHash.TryGetValue(hash, out var assets)) {
                texturesByObjectIdHash.Add(hash, new VegetationAssets(objectId, [path]));
            }
            else if (!string.Equals(assets.ObjectId, objectId, StringComparison.Ordinal)) {
                throw new InvalidDataException($"Vegetation object identifier hash collision between '{assets.ObjectId}' and '{objectId}'.");
            }
            else {
                assets.Paths.Add(path);
            }
        }
    }

    public bool TryBuild(uint objectIdHash, out ImportedModelMesh[] meshes)
    {
        if (builtByObjectIdHash.TryGetValue(objectIdHash, out var cachedMeshes)) {
            meshes = cachedMeshes ?? [];
            return cachedMeshes is not null;
        }

        if (!texturesByObjectIdHash.TryGetValue(objectIdHash, out var assets)) {
            builtByObjectIdHash.Add(objectIdHash, null);
            meshes = [];
            return false;
        }

        meshes = assets.Paths.Select(path => CreateMesh(assets.ObjectId, LoadTexture(path))).ToArray();
        builtByObjectIdHash.Add(objectIdHash, meshes);
        return true;
    }

    public void ClearCache() => builtByObjectIdHash.Clear();

    private static string ReadVegetationObjectId(string path, string name)
    {
        var metadataPath = Path.ChangeExtension(path, ".json");
        if (!File.Exists(metadataPath))
            throw new InvalidDataException($"Vegetation atlas '{path}' is missing full object-ID metadata.");

        using var metadata = JsonDocument.Parse(File.ReadAllText(metadataPath));
        var root = metadata.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("objectId", out var objectIdValue)
            || objectIdValue.ValueKind != JsonValueKind.String
            || objectIdValue.GetString() is not { } objectId
            || !IsNativeVegetationObjectId(objectId)
            || !(string.Equals(name, objectId, StringComparison.Ordinal)
                || name.StartsWith($"{objectId}-", StringComparison.Ordinal)))
            throw new InvalidDataException($"Vegetation atlas '{path}' has invalid full object-ID metadata.");

        return objectId;
    }

    private static bool IsNativeVegetationObjectId(string objectId)
    {
        var parts = objectId.Split('.', 3);
        return parts.Length == 3
            && parts[0].Length > 0
            && parts[0].All(char.IsAsciiLetterOrDigit)
            && parts[1] is "scenery_small" or "scenery_large"
            && parts[2].Length > 0
            && parts[2].All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-');
    }

    private VegetationTexture LoadTexture(string path)
    {
        var image = ExternalMaterialTextures.Load(path);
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

        var packed = ExternalMaterialTextures.LoadPacked(path, image.Width, image.Height);
        return new VegetationTexture(image, packed.Normal, packed.Specular, anchorY);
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

    private sealed class VegetationAssets(string objectId, List<string> paths)
    {
        public string ObjectId { get; } = objectId;
        public List<string> Paths { get; } = paths;
    }

    private sealed record VegetationTexture(
        ImportedModelTexture BaseColor,
        ImportedModelTexture Normal,
        ImportedModelTexture Specular,
        int GroundAnchorY);
}
