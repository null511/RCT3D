using RCT3D.Interop.Models;
using RCT3D.Simulation;
using Serilog;
using System.Numerics;
using System.Runtime.InteropServices;

namespace RCT3D.Render.Paths;

internal sealed class PathAccessoryMeshBuilder(PathAccessoryAssetLibrary assets)
{
    private const byte EdgeNorthEast = 0;
    private const byte EdgeSouthEast = 1;
    private const byte EdgeSouthWest = 2;
    private const byte EdgeNorthWest = 3;

    private readonly Dictionary<(PathAccessoryModel Model, int MeshIndex), BatchBuilder> _batches = new();


    public PathAccessoryBatch[] Build(ReadOnlySpan<RctTilePathData> paths, int mapWidth, int mapHeight, ObjectIdentityCatalog identities, Action<int, int>? reportProgress = null)
    {
        _batches.Clear();
        var missingModelsLogged = new HashSet<uint>();
        var loadedModels = new Dictionary<PathAccessoryModelDefinition, PathAccessoryModel>();

        var completedItems = 0;
        reportProgress?.Invoke(0, paths.Length);
        foreach (var path in paths) {
            if (completedItems > 0 && completedItems % 64 == 0)
                reportProgress?.Invoke(completedItems, paths.Length);
            completedItems++;
            if (path.IsInvisible || path is { IsLampAddition: false, IsBenchAddition: false, IsBinAddition: false }) continue;

            if ((uint)path.TileX >= (uint)mapWidth || (uint)path.TileY >= (uint)mapHeight)
                throw new InvalidDataException($"OpenRCT2 returned a path accessory outside the {mapWidth}x{mapHeight} map.");

            if (!assets.TryGetModel(path.AdditionIdHash, out var modelDefinition)) {
                if (missingModelsLogged.Add(path.AdditionIdHash)) {
                    var name = identities.GetAssetName("accessory", path.AdditionIdHash, "footpath_item");
                    Log.Warning("Missing path accessory model for {Object}; expected Assets\\footpath_item\\{AssetFile}",
                        identities.Describe("accessory", path.AdditionIdHash), name is null ? "<edition>.<object-name>.glb" : $"{name}.glb");
                }
                continue;
            }

            if (!loadedModels.TryGetValue(modelDefinition, out var model)) {
                model = assets.LoadModel(modelDefinition);
                loadedModels.Add(modelDefinition, model);
            }

            var baseHeight = path.BaseZ * WorldUnits.HeightPerBaseUnit + (path.IsSloped ? WorldUnits.HeightPerBaseUnit : 0.0f);

            var region = new RenderRegionCoordinate(
                path.TileX / RenderRegionLayout.RegionSizeInTiles,
                path.TileY / RenderRegionLayout.RegionSizeInTiles);

            for (byte edge = 0; edge < 4; edge++) {
                if ((path.Edges & (1 << edge)) != 0) continue;

                var (localX, localZ, edgeYaw) = path.IsBinAddition ? GetBinEdgePlacement(edge) : GetLampEdgePlacement(edge);
                var position = new Vector3(path.TileX * WorldUnits.TileSize + localX, baseHeight, path.TileY * WorldUnits.TileSize + localZ);
                var yaw = edgeYaw * (MathF.PI / 180.0f);
                var rotation = Matrix4x4.CreateRotationY(yaw);
                var transform = rotation * Matrix4x4.CreateTranslation(position);

                for (var meshIndex = 0; meshIndex < model.Data.Meshes.Length; meshIndex++) {
                    var mesh = model.Data.Meshes[meshIndex];
                    if (mesh.Vertices.Length == 0 || mesh.Indices.Length == 0) continue;

                    var key = (model, meshIndex);
                    if (!_batches.TryGetValue(key, out var batch)) {
                        batch = new BatchBuilder(mesh);
                        _batches.Add(key, batch);
                    }

                    batch.AddInstance(region, transform);
                }
            }
        }

        reportProgress?.Invoke(completedItems, paths.Length);

        return _batches.Select(pair => new PathAccessoryBatch(
            pair.Key.Model,
            pair.Key.MeshIndex,
            pair.Value.Mesh.Material,
            pair.Value.Mesh,
            pair.Value.Regions.Select(region => new ModelRegionBatch(
                region.Key,
                region.Value.Bounds,
                region.Value.Instances.ToArray())).ToArray())).ToArray();
    }

    private static (float X, float Z, float YawDegrees) GetLampEdgePlacement(byte edge)
    {
        var unit = WorldUnits.TileSize / 32.0f;

        return edge switch {
            EdgeNorthEast => (2.0f * unit, 16.0f * unit, 90.0f),
            EdgeSouthEast => (16.0f * unit, 30.0f * unit, 180.0f),
            EdgeSouthWest => (30.0f * unit, 16.0f * unit, -90.0f),
            EdgeNorthWest => (16.0f * unit, 2.0f * unit, 0.0f),
            _ => throw new ArgumentOutOfRangeException(nameof(edge)),
        };
    }

    private static (float X, float Z, float YawDegrees) GetBinEdgePlacement(byte edge)
    {
        const float unit = WorldUnits.TileSize / 32.0f;
        const float offset = 5f;
        const float center = 16f;
        const float offsetInv = 32f - offset;

        return edge switch {
            EdgeNorthEast => (offset * unit, center * unit, 90.0f),
            EdgeSouthEast => (center * unit, offsetInv * unit, 180.0f),
            EdgeSouthWest => (offsetInv * unit, center * unit, -90.0f),
            EdgeNorthWest => (center * unit, offset * unit, 0.0f),
            _ => throw new ArgumentOutOfRangeException(nameof(edge)),
        };
    }

    private static AxisAlignedBounds GetMeshBounds(ImportedModelMesh mesh)
    {
        var first = mesh.Vertices[0].Position;
        var bounds = new AxisAlignedBounds(first, first);
        for (var i = 1; i < mesh.Vertices.Length; i++)
            bounds = bounds.Encapsulate(mesh.Vertices[i].Position);

        return bounds;
    }

    private static AxisAlignedBounds TransformBounds(AxisAlignedBounds bounds, Matrix4x4 transform)
    {
        var first = Vector3.Transform(new Vector3(bounds.Min.X, bounds.Min.Y, bounds.Min.Z), transform);
        var transformed = new AxisAlignedBounds(first, first);
        for (var corner = 1; corner < 8; corner++) {
            var point = new Vector3(
                (corner & 1) == 0 ? bounds.Min.X : bounds.Max.X,
                (corner & 2) == 0 ? bounds.Min.Y : bounds.Max.Y,
                (corner & 4) == 0 ? bounds.Min.Z : bounds.Max.Z);

            transformed = transformed.Encapsulate(Vector3.Transform(point, transform));
        }

        return transformed;
    }

    internal sealed class BatchBuilder(ImportedModelMesh mesh)
    {
        private readonly AxisAlignedBounds meshBounds = GetMeshBounds(mesh);

        public ImportedModelMesh Mesh { get; } = mesh;
        public Dictionary<RenderRegionCoordinate, RegionBuilder> Regions { get; } = new();


        public void AddInstance(RenderRegionCoordinate region, Matrix4x4 transform, Vector4? colorBody = null, Vector4? colorTrim = null, Vector4? colorTertiary = null)
        {
            if (!Regions.TryGetValue(region, out var regionBuilder)) {
                regionBuilder = new RegionBuilder();
                Regions.Add(region, regionBuilder);
            }

            regionBuilder.Add(new ModelInstance(transform) {
                ColorBody = ModelInstance.PackUnorm4x8(colorBody ?? Vector4.One),
                ColorTrim = ModelInstance.PackUnorm4x8(colorTrim ?? Vector4.One),
                ColorTertiary = ModelInstance.PackUnorm4x8(colorTertiary ?? Vector4.One)
            }, TransformBounds(meshBounds, transform));
        }
    }

    internal sealed class RegionBuilder
    {
        private bool hasBounds;

        public AxisAlignedBounds Bounds { get; private set; }
        public List<ModelInstance> Instances { get; } = new();

        public void Add(ModelInstance instance, AxisAlignedBounds bounds)
        {
            Bounds = hasBounds ? Bounds.Encapsulate(bounds) : bounds;
            hasBounds = true;
            Instances.Add(instance);
        }
    }
}

internal sealed record PathAccessoryBatch(
    PathAccessoryModel Model,
    int MeshIndex,
    ImportedModelMaterial Material,
    ImportedModelMesh Mesh,
    ModelRegionBatch[] Regions);

internal sealed record ModelRegionBatch(
    RenderRegionCoordinate Region,
    AxisAlignedBounds Bounds,
    ModelInstance[] Instances)
{
    public uint FirstInstance { get; init; }
    public uint InstanceCount => (uint)Instances.Length;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ModelInstance(Matrix4x4 transform)
{
    public Matrix4x4 Transform = transform;
    public Matrix4x4 PreviousTransform = transform;
    public float MotionHistoryValid;
    public uint ColorBody = uint.MaxValue;
    public uint ColorTrim = uint.MaxValue;
    public uint ColorTertiary = uint.MaxValue;

    public static uint PackUnorm4x8(Vector4 color)
    {
        static uint PackChannel(float value) => (uint)Math.Clamp((int)MathF.Round(Math.Clamp(value, 0.0f, 1.0f) * 255.0f), 0, 255);

        return PackChannel(color.X)
            | (PackChannel(color.Y) << 8)
            | (PackChannel(color.Z) << 16)
            | (PackChannel(color.W) << 24);
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct VegetationInstance(Matrix4x4 transform, Vector4 dimensions, Vector4 texture)
{
    public Matrix4x4 Transform = transform;
    public Vector4 Dimensions = dimensions;
    public Vector4 Texture = texture;
}
