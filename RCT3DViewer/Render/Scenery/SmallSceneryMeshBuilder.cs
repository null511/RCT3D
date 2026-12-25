using RCT3D.Interop.Models;
using RCT3D.Render.Paths;
using RCT3D.Simulation;
using RCT3D.Render.StaticLighting;
using Serilog;
using System.Numerics;

namespace RCT3D.Render.Scenery;

internal sealed class SmallSceneryMeshBuilder(SmallSceneryAssetLibrary assets)
{
    private const float OpenRCT2UnitToWorld = WorldUnits.TileSize / 32.0f;
    private readonly Dictionary<ImportedModelMesh, Dictionary<SceneryRenderLayer, PathAccessoryMeshBuilder.BatchBuilder>> batchesByMesh = new(ReferenceEqualityComparer.Instance);
    public List<StaticPointLight> Lights { get; } = [];

    public SmallSceneryBatch[] Build(ReadOnlySpan<RctSmallSceneryData> scenery, ReadOnlySpan<RctPaletteEntry> palette,
        int mapWidth, int mapHeight, ObjectIdentityCatalog identities, Action<int, int>? reportProgress = null)
    {
        batchesByMesh.Clear();
        Lights.Clear();
        if (scenery.IsEmpty) {
            reportProgress?.Invoke(0, 0);
            return [];
        }
        if (palette.Length != 256)
            throw new InvalidDataException($"Small scenery recolouring requires 256 palette entries; received {palette.Length}.");

        var missingLogged = new HashSet<uint>();
        var loadedModels = new Dictionary<SmallSceneryModelDefinition, ImportedModelData>();
        reportProgress?.Invoke(0, scenery.Length);
        for (var index = 0; index < scenery.Length; index++) {
            if (index > 0 && index % 64 == 0)
                reportProgress?.Invoke(index, scenery.Length);
            var item = scenery[index];
            var tileX = item.X / 32;
            var tileY = item.Y / 32;
            if (item.X < 0 || item.Y < 0 || item.Z < 0 || (uint)tileX >= (uint)mapWidth || (uint)tileY >= (uint)mapHeight)
                throw new InvalidDataException($"OpenRCT2 returned small scenery outside the {mapWidth}x{mapHeight} map.");
            if (item.Direction > 3)
                throw new InvalidDataException($"OpenRCT2 returned invalid small scenery direction {item.Direction} at tile ({tileX}, {tileY}).");

            if (!assets.TryGet(item.ObjectIdHash, out var definition)) {
                if (missingLogged.Add(item.ObjectIdHash)) {
                    var name = identities.GetAssetName("small_scenery", item.ObjectIdHash, "scenery_small");
                    Log.Warning("Missing small scenery model for {Object}; expected Assets\\scenery_small\\{AssetDirectory}\\mesh.glb",
                        identities.Describe("small_scenery", item.ObjectIdHash), name ?? "<edition>.<object-name>");
                }
                continue;
            }

            if (!loadedModels.TryGetValue(definition, out var model)) {
                model = assets.LoadModel(definition);
                loadedModels.Add(definition, model);
            }

            var position = new Vector3(item.X, item.Z, item.Y) * OpenRCT2UnitToWorld;
            var yaw = item.Direction * (MathF.PI / 2.0f);
            var transform = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(position);
            if (definition.Metadata.Light is { } light)
                Lights.Add(new StaticPointLight(Vector3.Transform(light.Offset, transform), light.Color, light.Range));
            var region = new RenderRegionCoordinate(tileX / RenderRegionLayout.RegionSizeInTiles, tileY / RenderRegionLayout.RegionSizeInTiles);
            var colors = (ToColor(palette[item.PrimaryPaletteIndex]), ToColor(palette[item.SecondaryPaletteIndex]), ToColor(palette[item.TertiaryPaletteIndex]));

            foreach (var mesh in model.Meshes) {
                if (mesh.Vertices.Length == 0 || mesh.Indices.Length == 0) continue;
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

        reportProgress?.Invoke(scenery.Length, scenery.Length);
        return batchesByMesh.SelectMany(meshBatches => meshBatches.Value.Select(layerBatch => (
                Mesh: meshBatches.Key, Layer: layerBatch.Key, Builder: layerBatch.Value)))
            .Where(batch => batch.Builder.Mesh.Vertices.Length > 0 && batch.Builder.Mesh.Indices.Length > 0)
            .Select(batch => new SmallSceneryBatch(batch.Mesh, batch.Layer,
                batch.Builder.Regions.Select(region => new ModelRegionBatch(region.Key, region.Value.Bounds, region.Value.Instances.ToArray())).ToArray()))
            .ToArray();
    }

    private static Vector4 ToColor(RctPaletteEntry color) =>
        new(color.Red / 255.0f, color.Green / 255.0f, color.Blue / 255.0f, 1.0f);
}

internal sealed record SmallSceneryBatch(ImportedModelMesh Mesh, SceneryRenderLayer Layer, ModelRegionBatch[] Regions);
