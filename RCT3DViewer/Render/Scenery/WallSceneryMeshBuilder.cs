using RCT3D.Interop.Models;
using RCT3D.Render.Paths;
using RCT3D.Simulation;
using System.Numerics;
using Serilog;

namespace RCT3D.Render.Scenery;

internal sealed class WallSceneryMeshBuilder(WallSceneryAssetLibrary assets)
{
    private readonly Dictionary<ImportedModelMesh, Dictionary<SceneryRenderLayer, PathAccessoryMeshBuilder.BatchBuilder>> batchesByMesh = new(ReferenceEqualityComparer.Instance);

    public WallModelBatch[] Build(ReadOnlySpan<RctWallSceneryData> walls, ReadOnlySpan<RctPaletteEntry> palette, int mapWidth, int mapHeight, ObjectIdentityCatalog identities, Action<int, int>? reportProgress = null)
    {
        batchesByMesh.Clear();
        var missingVariantsLogged = new HashSet<(uint ObjectIdHash, bool Sloped)>();
        if (walls.IsEmpty) {
            reportProgress?.Invoke(0, 0);
            return [];
        }

        if (palette.Length != 256)
            throw new InvalidDataException($"Wall scenery recolouring requires 256 palette entries; received {palette.Length}.");

        var completedItems = 0;
        reportProgress?.Invoke(0, walls.Length);
        foreach (var wall in walls) {
            if (completedItems > 0 && completedItems % 64 == 0)
                reportProgress?.Invoke(completedItems, walls.Length);
            completedItems++;
            if ((uint)wall.TileX >= (uint)mapWidth || (uint)wall.TileY >= (uint)mapHeight)
                throw new InvalidDataException($"OpenRCT2 returned wall scenery outside the {mapWidth}x{mapHeight} map.");
            
            if (wall.Slope > 2)
                throw new InvalidDataException($"OpenRCT2 returned unsupported wall slope {wall.Slope} at tile ({wall.TileX}, {wall.TileY}).");

            var sloped = wall.Slope != 0;
            if (!assets.TryGet(wall.ObjectIdHash, out var definition)) {
                if (missingVariantsLogged.Add((wall.ObjectIdHash, sloped))) {
                    var name = identities.GetAssetName("wall", wall.ObjectIdHash, "scenery_wall");
                    Log.Warning("Missing wall scenery variant {Variant} for {Object}; expected under Assets\\scenery_wall\\{AssetDirectory}",
                        sloped ? "diagonal.glb" : "flat.glb", identities.Describe("wall", wall.ObjectIdHash), name ?? "<edition>.<object-name>");
                }
                continue;
            }

            var model = sloped ? definition.Diagonal : definition.Flat;

            if (model is null) {
                if (missingVariantsLogged.Add((wall.ObjectIdHash, sloped)))
                    Log.Warning("Missing wall scenery variant {Variant} in {Directory} for {Object}",
                        sloped ? "diagonal.glb" : "flat.glb", definition.Directory, identities.Describe("wall", wall.ObjectIdHash));
                continue;
            }

            var region = new RenderRegionCoordinate(
                wall.TileX / RenderRegionLayout.RegionSizeInTiles,
                wall.TileY / RenderRegionLayout.RegionSizeInTiles);

            var edge = WallPlacement.FromNativeDirection(wall.Direction);
            var originHeight = wall.BaseHeight * WorldUnits.HeightPerBaseUnit;
            if (sloped) originHeight += WorldUnits.HeightPerBaseUnit;

            // Opposite edges share a base yaw but have opposite native slope directions.
            var reverseDiagonal = sloped && (wall.Slope == 1) == (wall.Direction >= 2);
            var transform = WallPlacement.CreateTransform(wall.TileX, wall.TileY, edge, originHeight, reverseDiagonal);

            var colors = (
                ToColor(palette[wall.PrimaryPaletteIndex]),
                ToColor(palette[wall.SecondaryPaletteIndex]),
                ToColor(palette[wall.TertiaryPaletteIndex]));

            foreach (var mesh in model.Meshes) {
                if (!batchesByMesh.TryGetValue(mesh, out var batchesByLayer)) {
                    batchesByLayer = new Dictionary<SceneryRenderLayer, PathAccessoryMeshBuilder.BatchBuilder>();
                    batchesByMesh.Add(mesh, batchesByLayer);
                }
                if (!batchesByLayer.TryGetValue(definition.Metadata.Layer, out var batch)) {
                    batch = new PathAccessoryMeshBuilder.BatchBuilder(mesh);
                    batchesByLayer.Add(definition.Metadata.Layer, batch);
                }

                batch.AddInstance(region, transform, colors.Item1, colors.Item2, colors.Item3);
            }
        }

        reportProgress?.Invoke(completedItems, walls.Length);

        return batchesByMesh.SelectMany(meshBatches => meshBatches.Value.Select(layerBatch => (
                Mesh: meshBatches.Key, Layer: layerBatch.Key, Builder: layerBatch.Value)))
            .Where(batch => batch.Builder.Mesh.Vertices.Length > 0 && batch.Builder.Mesh.Indices.Length > 0)
            .Select(batch => new WallModelBatch(
                batch.Mesh,
                batch.Layer,
                batch.Builder.Regions.Select(region => new ModelRegionBatch(
                    region.Key,
                    region.Value.Bounds,
                    region.Value.Instances.ToArray())).ToArray()))
            .ToArray();
    }

    private static Vector4 ToColor(RctPaletteEntry color) =>
        new(color.Red / 255.0f, color.Green / 255.0f, color.Blue / 255.0f, 1.0f);
}

internal sealed record WallModelBatch(ImportedModelMesh Mesh, SceneryRenderLayer Layer, ModelRegionBatch[] Regions);
