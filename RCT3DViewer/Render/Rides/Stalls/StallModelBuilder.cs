using RCT3D.Interop.Models;
using RCT3D.Render.Paths;
using RCT3D.Render.Rides.Entrances;
using RCT3D.Render.Terrain;
using RCT3D.Simulation;
using Serilog;
using System.Numerics;

namespace RCT3D.Render.Rides.Stalls;

internal sealed class StallModelBuilder
{
    public StallModelBuildResult Build(ReadOnlySpan<RctTrackElementData> tracks, int mapWidth, int mapHeight, ObjectIdentityCatalog identities)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Assets", "ride");
        var pathsByHash = new Dictionary<uint, string>();
        if (Directory.Exists(directory)) {
            foreach (var path in Directory.EnumerateFiles(directory)) {
                if (!string.Equals(Path.GetExtension(path), ".glb", StringComparison.OrdinalIgnoreCase)) continue;

                var fileName = Path.GetFileNameWithoutExtension(path);
                var separator = fileName.IndexOf('.');
                if (separator <= 0 || separator == fileName.Length - 1)
                    throw new InvalidDataException($"Ride model must be named <edition>.<object-name>.glb: '{fileName}'.");

                var objectId = $"{fileName[..separator]}.ride.{fileName[(separator + 1)..]}";
                var hash = TerrainMaterialLibrary.HashObjectId(objectId);
                if (hash == 0 || !pathsByHash.TryAdd(hash, path))
                    throw new InvalidDataException($"Stall object identifier hash collision or duplicate: '{objectId}'.");
            }
        }

        var models = new Dictionary<uint, PathAccessoryMeshBuilder.BatchBuilder[]>();
        var missingHashes = new HashSet<uint>();
        var unsupportedHashes = new HashSet<uint>();
        var placeholders = new List<RctTrackElementData>();
        foreach (ref readonly var track in tracks) {
            if (track.IsShopOrFacility == 0) continue;

            if (track.ObjectIdHash == 0 || !pathsByHash.TryGetValue(track.ObjectIdHash, out var path)) {
                placeholders.Add(track);
                if (missingHashes.Add(track.ObjectIdHash)) {
                    var name = identities.GetAssetName("ride", track.ObjectIdHash, "ride");
                    Log.Warning("Missing stall model for {Object}; expected Assets\\ride\\{AssetFile}; retaining blue placeholder",
                        identities.Describe("ride", track.ObjectIdHash), name is null ? "<edition>.<object-name>.glb" : $"{name}.glb");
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
                var model = new SharpGltfModelLoader().Load(path);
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
            var region = new RenderRegionCoordinate(
                track.TileX / RenderRegionLayout.RegionSizeInTiles,
                track.TileY / RenderRegionLayout.RegionSizeInTiles);

            foreach (var batch in batches)
                batch.AddInstance(region, transform);
        }

        var modelBatches = models.Values.SelectMany(batches => batches).Select(batch => new RideEntranceModelBatch(
            batch.Mesh,
            batch.Regions.Select(region => new ModelRegionBatch(
                region.Key, region.Value.Bounds, region.Value.Instances.ToArray())).ToArray())).ToArray();
        return new StallModelBuildResult(modelBatches, placeholders.ToArray());
    }
}

internal sealed record StallModelBuildResult(RideEntranceModelBatch[] Models, RctTrackElementData[] Placeholders);
