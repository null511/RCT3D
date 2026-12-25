using RCT3D.Interop.Models;
using RCT3D.Render.Paths;
using RCT3D.Render.Rides.Entrances;
using RCT3D.Render.StaticLighting;
using RCT3D.Render.Terrain;
using RCT3D.Simulation;
using Serilog;
using System.Numerics;

namespace RCT3D.Render.Rides.Stalls;

internal sealed class StallModelBuilder(StallAssetLibrary assets)
{
    public StallModelBuildResult Build(ReadOnlySpan<RctTrackElementData> tracks, int mapWidth, int mapHeight, ObjectIdentityCatalog identities, ReadOnlySpan<RctPaletteEntry> palette)
    {
        if (palette.Length != 256)
            throw new InvalidDataException($"Stall recolouring requires 256 palette entries; received {palette.Length}.");

        var models = new Dictionary<uint, PathAccessoryMeshBuilder.BatchBuilder[]>();
        var missingHashes = new HashSet<uint>();
        var unsupportedHashes = new HashSet<uint>();
        var placeholders = new List<RctTrackElementData>();
        var lights = new List<StaticPointLight>();
        foreach (ref readonly var track in tracks) {
            if (track.IsShopOrFacility == 0) continue;

            if (track.ObjectIdHash == 0 || !assets.TryGet(track.ObjectIdHash, out var definition)) {
                placeholders.Add(track);
                if (missingHashes.Add(track.ObjectIdHash)) {
                    var name = identities.GetAssetName("ride", track.ObjectIdHash, "ride");
                    Log.Warning("Missing stall model for {Object}; expected Assets\\ride\\{AssetDirectory}\\mesh.glb; retaining blue placeholder",
                        identities.Describe("ride", track.ObjectIdHash), name ?? "<edition>.<object-name>");
                }
                continue;
            }

            if (track.SequenceCount != 1 || track.Sequence != 0) {
                placeholders.Add(track);
                if (unsupportedHashes.Add(track.ObjectIdHash))
                    Log.Warning("Stall {Object} has a multi-tile track; retaining blue placeholders", identities.Describe("ride", track.ObjectIdHash));
                continue;
            }

            if ((uint)track.TileX >= (uint)mapWidth || (uint)track.TileY >= (uint)mapHeight)
                throw new InvalidDataException($"OpenRCT2 returned a stall outside the {mapWidth}x{mapHeight} map.");
            if (track.Direction > 3)
                throw new InvalidDataException($"OpenRCT2 returned an invalid stall direction {track.Direction}.");

            if (!models.TryGetValue(track.ObjectIdHash, out var batches)) {
                var model = assets.LoadModel(definition);
                batches = model.Meshes.Select(mesh => new PathAccessoryMeshBuilder.BatchBuilder(mesh)).ToArray();
                models.Add(track.ObjectIdHash, batches);
            }

            var position = new Vector3(
                (track.TileX + 0.5f) * WorldUnits.TileSize,
                track.BaseHeight * WorldUnits.HeightPerBaseUnit,
                (track.TileY + 0.5f) * WorldUnits.TileSize);
            // A direction-zero shop faces -X; authored model forward is +Z.
            var yaw = (track.Direction - 1) * (MathF.PI * 0.5f);
            var transform = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(position);
            if (definition.Light is { } light)
                lights.Add(new StaticPointLight(Vector3.Transform(light.Offset, transform), light.Color, light.Range));
            var region = new RenderRegionCoordinate(
                track.TileX / RenderRegionLayout.RegionSizeInTiles,
                track.TileY / RenderRegionLayout.RegionSizeInTiles);

            var mainColor = ToColor(palette[track.MainPaletteIndex]);
            var additionalColor = ToColor(palette[track.AdditionalPaletteIndex]);
            var supportColor = ToColor(palette[track.SupportPaletteIndex]);
            foreach (var batch in batches)
                batch.AddInstance(region, transform, mainColor, additionalColor, supportColor);
        }

        var modelBatches = models.Values.SelectMany(batches => batches).Select(batch => new RideEntranceModelBatch(
            batch.Mesh,
            batch.Regions.Select(region => new ModelRegionBatch(
                region.Key, region.Value.Bounds, region.Value.Instances.ToArray())).ToArray())).ToArray();
        return new StallModelBuildResult(modelBatches, placeholders.ToArray()) { Lights = lights.ToArray() };
    }

    private static Vector4 ToColor(RctPaletteEntry color) =>
        new(color.Red / 255.0f, color.Green / 255.0f, color.Blue / 255.0f, 1.0f);
}

internal sealed record StallModelBuildResult(RideEntranceModelBatch[] Models, RctTrackElementData[] Placeholders)
{
    public StaticPointLight[] Lights { get; init; } = [];
}
