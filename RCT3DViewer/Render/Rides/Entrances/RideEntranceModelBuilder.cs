using RCT3D.Interop.Models;
using RCT3D.Render.Paths;
using RCT3D.Render.StaticLighting;
using RCT3D.Render.Terrain;
using Serilog;
using System.Numerics;

namespace RCT3D.Render.Rides.Entrances;

internal sealed class RideEntranceModelBuilder
{
    private static readonly Dictionary<(uint StationId, RctRideEntranceType Type), string> modelPaths = new();
    private static readonly uint plainStationId = TerrainMaterialLibrary.HashObjectId("rct2.station.plain");
    private static readonly uint noEntranceStationId = TerrainMaterialLibrary.HashObjectId("openrct2.station.noentrance");
    private static readonly uint noPlatformNoEntranceStationId = TerrainMaterialLibrary.HashObjectId("openrct2.station.noplatformnoentrance");

    public List<StaticPointLight> Lights { get; } = [];

    static RideEntranceModelBuilder()
    {
        Map("rct2.station.plain", Path.Combine("Plain", "entrance.glb"), RctRideEntranceType.Entrance);
        Map("rct2.station.plain", Path.Combine("Plain", "exit.glb"), RctRideEntranceType.Exit);
    }

    private static void Map(string objectId, string stationFile, RctRideEntranceType type)
    {
        var key = (TerrainMaterialLibrary.HashObjectId(objectId), type);
        modelPaths[key] = Path.Combine("Station", stationFile);
    }

    public RideEntranceModelBatch[] Build(ReadOnlySpan<RctRideEntranceData> entrances, int mapWidth, int mapHeight)
    {
        Lights.Clear();
        var models = new Dictionary<string, (PathAccessoryMeshBuilder.BatchBuilder[] Batches, LightMetadata? Light)>();
        var missingStyles = 0;

        foreach (ref readonly var entrance in entrances) {
            if (entrance.EntranceType is not (RctRideEntranceType.Entrance or RctRideEntranceType.Exit))
                throw new InvalidDataException($"OpenRCT2 returned an invalid ride entrance type {(byte)entrance.EntranceType}.");

            if (entrance.StationObjectIdHash == noEntranceStationId || entrance.StationObjectIdHash == noPlatformNoEntranceStationId)
                continue;

            if (entrance.StationObjectIdHash == 0) missingStyles++;
            if (!modelPaths.TryGetValue((entrance.StationObjectIdHash, entrance.EntranceType), out var relativePath))
                relativePath = modelPaths[(plainStationId, entrance.EntranceType)];

            if ((uint)entrance.TileX >= (uint)mapWidth || (uint)entrance.TileY >= (uint)mapHeight)
                throw new InvalidDataException($"OpenRCT2 returned a ride entrance or exit outside the {mapWidth}x{mapHeight} map.");
            
            if (entrance.Direction > 3)
                throw new InvalidDataException($"OpenRCT2 returned an invalid ride entrance or exit direction {entrance.Direction}.");

            if (!models.TryGetValue(relativePath, out var asset)) {
                var path = Path.Combine(AppContext.BaseDirectory, "Assets", relativePath);
                var model = new SharpGltfModelLoader().Load(path);
                asset = (model.Meshes.Select(mesh => new PathAccessoryMeshBuilder.BatchBuilder(mesh)).ToArray(),
                    LightMetadata.LoadFile(Path.ChangeExtension(path, ".json")));
                models.Add(relativePath, asset);
            }

            var position = new Vector3(
                (entrance.TileX + 0.5f) * WorldUnits.TileSize,
                entrance.BaseHeight * WorldUnits.HeightPerBaseUnit,
                (entrance.TileY + 0.5f) * WorldUnits.TileSize);

            // Native direction points towards the station; model forward is +Z.
            var yaw = (entrance.Direction - 1) * (MathF.PI * 0.5f);
            var transform = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(position);

            var region = new RenderRegionCoordinate(
                entrance.TileX / RenderRegionLayout.RegionSizeInTiles,
                entrance.TileY / RenderRegionLayout.RegionSizeInTiles);

            foreach (var batch in asset.Batches)
                batch.AddInstance(region, transform);
            if (asset.Light is { } light)
                Lights.Add(new StaticPointLight(Vector3.Transform(light.Offset, transform), light.Color, light.Range));
        }

        if (missingStyles > 0)
            Log.Warning("Station style unavailable for {Count} ride entrances or exits; using plain models", missingStyles);

        return models.Values.SelectMany(asset => asset.Batches).Select(batch => new RideEntranceModelBatch(
            batch.Mesh,
            batch.Regions.Select(region => new ModelRegionBatch(
                region.Key, region.Value.Bounds, region.Value.Instances.ToArray())).ToArray())).ToArray();
    }
}

internal sealed record RideEntranceModelBatch(ImportedModelMesh Mesh, ModelRegionBatch[] Regions);
