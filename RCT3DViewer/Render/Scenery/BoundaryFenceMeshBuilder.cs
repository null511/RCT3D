using RCT3D.Interop.Models;
using RCT3D.Render.Paths;
using RCT3D.Render.Terrain;
using System.Numerics;

namespace RCT3D.Render.Scenery;

internal sealed class BoundaryFenceMeshBuilder
{
    private const float Inset = 0.0625f;


    public BoundaryFenceBatch[] Build(ReadOnlySpan<RctTileSurfaceData> surfaces, int mapWidth, int mapHeight)
    {
        if (mapWidth <= 0 || mapHeight <= 0 || (long)mapWidth * mapHeight != surfaces.Length)
            throw new InvalidDataException($"Boundary fence surface data does not match the {mapWidth}x{mapHeight} map.");

        var models = new Dictionary<bool, PathAccessoryMeshBuilder.BatchBuilder[]>();
        const float center = WorldUnits.TileSize * 0.5f;
        const float farEdge = WorldUnits.TileSize - Inset;

        for (var y = 0; y < mapHeight; y++)
        for (var x = 0; x < mapWidth; x++) {
            ref readonly var surface = ref surfaces[y * mapWidth + x];

            if ((surface.ParkFences & ~0x0F) != 0)
                throw new InvalidDataException($"Invalid park boundary mask {surface.ParkFences:X2} at tile ({x}, {y}).");

            if (surface.ParkFences == 0) continue;

            TerrainSurfaceSampler.GetCornerHeights(surface, out var north, out var east, out var south, out var west);

            var region = new RenderRegionCoordinate(
                x / RenderRegionLayout.RegionSizeInTiles,
                y / RenderRegionLayout.RegionSizeInTiles);

            for (var edge = 0; edge < 4; edge++) {
                if ((surface.ParkFences & (1 << edge)) == 0) continue;

                // Native park-fence bits differ from path connection edge numbering.
                var (localX, localZ, startHeight, endHeight, yaw) = edge switch {
                    0 => (center, farEdge, west, north, 0.0f),
                    1 => (farEdge, center, east, north, -MathF.PI * 0.5f),
                    2 => (center, Inset, south, east, 0.0f),
                    3 => (Inset, center, south, west, -MathF.PI * 0.5f),
                    _ => throw new ArgumentOutOfRangeException(nameof(edge)),
                };

                var difference = endHeight - startHeight;
                var sloped = difference != 0.0f;
                if (sloped && MathF.Abs(difference) != WorldUnits.TerrainCornerHeightScale)
                    throw new InvalidDataException($"Unsupported park boundary height difference {difference} at tile ({x}, {y}), mask bit {1 << edge:X2}.");

                if (!models.TryGetValue(sloped, out var batches)) {
                    var path = Path.Combine(AppContext.BaseDirectory, "Assets", "fence", sloped ? "boundary-diag.glb" : "boundary-flat.glb");
                    var model = new SharpGltfModelLoader().Load(path);
                    batches = model.Meshes.Select(mesh => new PathAccessoryMeshBuilder.BatchBuilder(mesh)).ToArray();
                    models.Add(sloped, batches);
                }

                // The diagonal model's local -X end is higher; reverse its span for rising edges.
                if (difference > 0.0f)
                    yaw += MathF.PI;

                var position = new Vector3(
                    x * WorldUnits.TileSize + localX,
                    (startHeight + endHeight) * 0.5f,
                    y * WorldUnits.TileSize + localZ);

                var transform = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(position);

                foreach (var batch in batches)
                    batch.AddInstance(region, transform);
            }
        }

        return models.Values.SelectMany(batches => batches).Select(batch => new BoundaryFenceBatch(
            batch.Mesh,
            batch.Regions.Select(region => new ModelRegionBatch(
                region.Key, region.Value.Bounds, region.Value.Instances.ToArray())).ToArray())).ToArray();
    }
}

internal sealed record BoundaryFenceBatch(ImportedModelMesh Mesh, ModelRegionBatch[] Regions);
