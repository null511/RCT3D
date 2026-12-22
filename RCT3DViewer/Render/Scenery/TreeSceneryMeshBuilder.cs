using RCT3D.Interop.Models;
using RCT3D.Render.Paths;
using System.Numerics;

namespace RCT3D.Render.Scenery;

internal sealed class TreeSceneryMeshBuilder(VegetationBuilder assets)
{
    private const float OpenRCT2UnitToWorld = WorldUnits.TileSize / 32.0f;

    private readonly Dictionary<ImportedModelMesh, TreeMeshBatchBuilder> batchesByMesh = new(ReferenceEqualityComparer.Instance);


    public void ClearCaches()
    {
        assets.ClearCache();
    }

    public TreeSceneryBatch[] Build(ReadOnlySpan<RctTreeSceneryData> trees, int mapWidth, int mapHeight, Action<int, int>? reportProgress = null)
    {
        if (trees.IsEmpty) {
            reportProgress?.Invoke(0, 0);
            return [];
        }

        batchesByMesh.Clear();

        var completedItems = 0;
        reportProgress?.Invoke(0, trees.Length);
        foreach (var tree in trees) {
            if (completedItems > 0 && completedItems % 64 == 0)
                reportProgress?.Invoke(completedItems, trees.Length);
            completedItems++;
            var tileX = tree.X / 32;
            var tileY = tree.Y / 32;
            if ((uint)tileX >= (uint)mapWidth || (uint)tileY >= (uint)mapHeight)
                throw new InvalidDataException($"OpenRCT2 returned a tree outside the {mapWidth}x{mapHeight} map.");

            var position = new Vector3(tree.X, tree.Z, tree.Y) * OpenRCT2UnitToWorld;
            var yaw = tree.Direction * (MathF.PI / 2.0f);
            if (!assets.TryBuild(tree.ObjectIdHash, out var meshes))
                continue;

            var transform = Matrix4x4.CreateRotationY(MathF.PI / 4.0f) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(position);

            var region = new RenderRegionCoordinate(
                tileX / RenderRegionLayout.RegionSizeInTiles,
                tileY / RenderRegionLayout.RegionSizeInTiles);

            foreach (var mesh in meshes) {
                if (!batchesByMesh.TryGetValue(mesh, out var batch)) {
                    batch = new TreeMeshBatchBuilder(mesh);
                    batchesByMesh.Add(mesh, batch);
                }

                batch.AddInstance(region, transform);
            }
        }

        reportProgress?.Invoke(completedItems, trees.Length);

        return batchesByMesh.Values
            .Where(batch => batch.Mesh.Vertices.Length > 0 && batch.Mesh.Indices.Length > 0)
            .Select(batch => new TreeSceneryBatch(
                batch.Mesh,
                batch.Mesh.Material,
                batch.Regions.Select(region => new ModelRegionBatch(
                    region.Key,
                    region.Value.Bounds,
                    region.Value.Instances.ToArray())).ToArray()))
            .ToArray();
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

    private sealed class TreeMeshBatchBuilder(ImportedModelMesh mesh)
    {
        private readonly AxisAlignedBounds meshBounds = GetMeshBounds(mesh);

        public ImportedModelMesh Mesh { get; } = mesh;
        public Dictionary<RenderRegionCoordinate, TreeRegionBatchBuilder> Regions { get; } = new();

        public void AddInstance(RenderRegionCoordinate region, Matrix4x4 transform)
        {
            if (!Regions.TryGetValue(region, out var regionBuilder)) {
                regionBuilder = new TreeRegionBatchBuilder();
                Regions.Add(region, regionBuilder);
            }

            var bounds = TransformBounds(meshBounds, transform);
            // Covers the 0.37-height shader displacement bound, with a small rounding margin.
            var windExtent = 0.38f * MathF.Max(0.0f, bounds.Max.Y - transform.Translation.Y);
            var windPadding = new Vector3(windExtent, 0.0f, windExtent);
            bounds = new AxisAlignedBounds(bounds.Min - windPadding, bounds.Max + windPadding);
            regionBuilder.Add(new ModelInstance(transform), bounds);
        }
    }

    private sealed class TreeRegionBatchBuilder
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

internal sealed record TreeSceneryBatch(
    ImportedModelMesh Mesh,
    ImportedModelMaterial Material,
    ModelRegionBatch[] Regions);
