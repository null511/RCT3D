using RCT3D.Interop.Models;
using RCT3D.Render.Paths;
using RCT3D.Render.Terrain;
using Serilog;

namespace RCT3D.Render.Scenery;

internal sealed class BoundaryFenceMeshBuilder(WallSceneryAssetLibrary assets)
{
    public WallModelBatch[] Build(ReadOnlySpan<RctTileSurfaceData> surfaces, int mapWidth, int mapHeight, Action<int, int>? reportProgress = null)
    {
        if (mapWidth <= 0 || mapHeight <= 0 || (long)mapWidth * mapHeight != surfaces.Length)
            throw new InvalidDataException($"Boundary fence surface data does not match the {mapWidth}x{mapHeight} map.");

        var batches = new Dictionary<ImportedModelMesh, PathAccessoryMeshBuilder.BatchBuilder>(ReferenceEqualityComparer.Instance);
        var missingVariantsLogged = new HashSet<bool>();
        var boundaryLayer = assets.ParkBoundary?.Metadata.Layer ?? SceneryRenderLayer.Solid;

        reportProgress?.Invoke(0, mapHeight);
        for (var y = 0; y < mapHeight; y++) {
            for (var x = 0; x < mapWidth; x++) {
                ref readonly var surface = ref surfaces[y * mapWidth + x];

                if ((surface.ParkFences & ~0x0F) != 0)
                    throw new InvalidDataException($"Invalid park boundary mask {surface.ParkFences:X2} at tile ({x}, {y}).");
                if (surface.ParkFences == 0) continue;

                TerrainSurfaceSampler.GetCornerHeights(surface, out var north, out var east, out var south, out var west);
                var region = new RenderRegionCoordinate(
                    x / RenderRegionLayout.RegionSizeInTiles,
                    y / RenderRegionLayout.RegionSizeInTiles);

                for (var fenceBit = 0; fenceBit < 4; fenceBit++) {
                    if ((surface.ParkFences & (1 << fenceBit)) == 0) continue;

                    var (edge, startHeight, endHeight) = fenceBit switch {
                        0 => (WallTileEdge.South, west, north),
                        1 => (WallTileEdge.East, east, north),
                        2 => (WallTileEdge.North, south, east),
                        3 => (WallTileEdge.West, south, west),
                        _ => throw new ArgumentOutOfRangeException(nameof(fenceBit)),
                    };

                    var difference = endHeight - startHeight;
                    var sloped = difference != 0.0f;
                    if (sloped && MathF.Abs(difference) != WorldUnits.TerrainCornerHeightScale)
                        throw new InvalidDataException($"Unsupported park boundary height difference {difference} at tile ({x}, {y}), mask bit {1 << fenceBit:X2}.");

                    var model = sloped ? assets.ParkBoundary?.Diagonal : assets.ParkBoundary?.Flat;
                    if (model is null) {
                        if (missingVariantsLogged.Add(sloped))
                            Log.Warning("Missing park boundary variant Assets\\scenery_wall\\park_boundary\\{Variant}",
                                sloped ? "diagonal.glb" : "flat.glb");
                        continue;
                    }

                    var transform = WallPlacement.CreateTransform(x, y, edge, (startHeight + endHeight) * 0.5f,
                        reverseDiagonal: difference < 0.0f);

                    foreach (var mesh in model.Meshes) {
                        if (!batches.TryGetValue(mesh, out var batch)) {
                            batch = new PathAccessoryMeshBuilder.BatchBuilder(mesh);
                            batches.Add(mesh, batch);
                        }
                        batch.AddInstance(region, transform);
                    }
                }
            }

            reportProgress?.Invoke(y + 1, mapHeight);
        }

        return batches.Values.Select(batch => new WallModelBatch(
            batch.Mesh,
            boundaryLayer,
            batch.Regions.Select(region => new ModelRegionBatch(
                region.Key, region.Value.Bounds, region.Value.Instances.ToArray())).ToArray())).ToArray();
    }
}
