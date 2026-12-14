using RCT3D.Interop.Models;
using RCT3D.Render.Paths.Builders;
using RCT3D.Render.Terrain;
using System.Numerics;

namespace RCT3D.Render.Paths.Meshing;

internal sealed class PathMeshBuilder(PathMaterialLibrary materials, PathSurfaceMaterials surfaceMaterials)
{
    private static readonly uint woodenRailingIdHash = TerrainMaterialLibrary.HashObjectId("rct2.footpath_railings.wood");
    private readonly Dictionary<uint, PathTypeGeometryBuilder> buildersByRailingIdHash = new();


    public static RctTilePathData[] GetVisibleSurfaces(PathMaterialLibrary materials, ReadOnlySpan<RctTilePathData> paths, ReadOnlySpan<RctTileSurfaceData> surfaces, int mapWidth, int mapHeight)
    {
        if (surfaces.Length < checked(mapWidth * mapHeight))
            throw new InvalidDataException("OpenRCT2 returned fewer terrain surfaces than the map dimensions require.");

        var builders = new Dictionary<uint, PathTypeGeometryBuilder>();
        var visible = new List<RctTilePathData>();

        foreach (var path in paths) {
            if ((uint)path.TileX >= (uint)mapWidth || (uint)path.TileY >= (uint)mapHeight)
                throw new InvalidDataException($"OpenRCT2 returned a path outside the {mapWidth}x{mapHeight} map.");

            if (!builders.TryGetValue(path.RailingsIdHash, out var builder)) {
                builder = PathGeometryBuilderResolver.Resolve(materials, path.RailingsIdHash);
                builders.Add(path.RailingsIdHash, builder);
            }

            if (builder.ShouldDrawSurface(path, surfaces[path.TileY * mapWidth + path.TileX]))
                visible.Add(path);
        }

        return visible.ToArray();
    }

    public PathMeshData Build(ReadOnlySpan<RctTilePathData> paths, ReadOnlySpan<RctTrackElementData> tracks,
        ReadOnlySpan<RctRideEntranceData> entrances, ReadOnlySpan<RctTileSurfaceData> surfaces,
        MapOccupancyMap occupancy, int mapWidth, int mapHeight, Action<int, int>? reportProgress = null)
    {
        if (surfaces.Length < checked(mapWidth * mapHeight))
            throw new InvalidDataException("OpenRCT2 returned fewer terrain surfaces than the map dimensions require.");

        if (occupancy.Width != mapWidth || occupancy.Height != mapHeight)
            throw new InvalidDataException("The occupancy map dimensions do not match the terrain map.");

        var pathsByRegion = new Dictionary<RenderRegionCoordinate, List<RctTilePathData>>();
        var railingPaths = new Dictionary<(int X, int Y), List<RctTilePathData>>();

        foreach (var path in paths) {
            if ((uint)path.TileX >= (uint)mapWidth || (uint)path.TileY >= (uint)mapHeight)
                throw new InvalidDataException($"OpenRCT2 returned a path outside the {mapWidth}x{mapHeight} map.");

            if (path is { IsSloped: true, SlopeDirection: > 3 })
                throw new InvalidDataException($"OpenRCT2 returned an invalid slope direction for the path at ({path.TileX}, {path.TileY}).");

            if (path.IsInvisible) continue;

            var region = new RenderRegionCoordinate(
                path.TileX / RenderRegionLayout.RegionSizeInTiles,
                path.TileY / RenderRegionLayout.RegionSizeInTiles);

            if (!pathsByRegion.TryGetValue(region, out var regionPaths)) {
                regionPaths = new List<RctTilePathData>();
                pathsByRegion.Add(region, regionPaths);
            }

            regionPaths.Add(path);

            var surface = surfaces[path.TileY * mapWidth + path.TileX];
            if (PathTypeGeometryBuilder.ShouldDrawRailings(materials, path, surface)) {
                if (!railingPaths.TryGetValue((path.TileX, path.TileY), out var tilePaths)) {
                    tilePaths = new List<RctTilePathData>();
                    railingPaths.Add((path.TileX, path.TileY), tilePaths);
                }
                tilePaths.Add(path);
            }
        }

        var buildingPlatformsByRegion = new Dictionary<RenderRegionCoordinate, List<RctTilePathData>>();
        foreach (var track in tracks) {
            if (track.IsShopOrFacility == 0) continue;
            AddBuildingPlatform(track.TileX, track.TileY, track.BaseHeight, track.Direction);
        }

        foreach (var entrance in entrances) {
            if (entrance.EntranceType is not (RctRideEntranceType.Entrance or RctRideEntranceType.Exit))
                throw new InvalidDataException($"OpenRCT2 returned an invalid ride entrance type {(byte)entrance.EntranceType}.");
            AddBuildingPlatform(entrance.TileX, entrance.TileY, entrance.BaseHeight, entrance.Direction);
        }

        void AddBuildingPlatform(int tileX, int tileY, byte baseHeight, byte direction)
        {
            if ((uint)tileX >= (uint)mapWidth || (uint)tileY >= (uint)mapHeight)
                throw new InvalidDataException($"OpenRCT2 returned a building platform outside the {mapWidth}x{mapHeight} map.");
            if (direction > 3)
                throw new InvalidDataException($"OpenRCT2 returned an invalid building platform direction {direction}.");

            var height = baseHeight * WorldUnits.HeightPerBaseUnit;
            if (occupancy.GetTerrainHeight(tileX, tileY, 0f, 0f) >= height
                && occupancy.GetTerrainHeight(tileX, tileY, 1f, 0f) >= height
                && occupancy.GetTerrainHeight(tileX, tileY, 1f, 1f) >= height
                && occupancy.GetTerrainHeight(tileX, tileY, 0f, 1f) >= height) return;

            var region = new RenderRegionCoordinate(
                tileX / RenderRegionLayout.RegionSizeInTiles,
                tileY / RenderRegionLayout.RegionSizeInTiles);
            if (!buildingPlatformsByRegion.TryGetValue(region, out var platforms)) {
                platforms = new List<RctTilePathData>();
                buildingPlatformsByRegion.Add(region, platforms);
            }

            // Native neSw wooden supports rotate to nwSe for odd directions.
            platforms.Add(new RctTilePathData {
                TileX = tileX,
                TileY = tileY,
                BaseZ = baseHeight,
                RailingsIdHash = woodenRailingIdHash,
                SupportOrientation = (direction & 1) == 0
                    ? RctPathSupportOrientation.NorthEastSouthWest
                    : RctPathSupportOrientation.NorthWestSouthEast
            });
        }

        var woodenBuilder = new WoodenPathGeometryBuilder(materials);
        var geometry = new PathMeshGeometry();
        var surfaceGeometry = new PathSurfaceMeshGeometry();
        var railingGeometry = new PathRailingMeshGeometry(80f) { RailingPaths = railingPaths };
        var supportGeometry = new PathRailingMeshGeometry(96f);
        var supportStations = new PathSupportStationRegistry();

        var regionCount = RenderRegionLayout.GetRegionCount(mapWidth) * RenderRegionLayout.GetRegionCount(mapHeight);
        var completedRegions = 0;
        reportProgress?.Invoke(0, regionCount);
        foreach (var region in RenderRegionLayout.Enumerate(mapWidth, mapHeight)) {
            if (!pathsByRegion.TryGetValue(region, out var regionPaths))
                regionPaths = [];
            if (!buildingPlatformsByRegion.TryGetValue(region, out var buildingPlatforms))
                buildingPlatforms = [];
            if (regionPaths.Count == 0 && buildingPlatforms.Count == 0) {
                reportProgress?.Invoke(++completedRegions, regionCount);
                continue;
            }

            geometry.BeginRegion(region);
            surfaceGeometry.BeginRegion(region);
            railingGeometry.BeginRegion(region);

            foreach (var path in regionPaths) {
                if (!buildersByRailingIdHash.TryGetValue(path.RailingsIdHash, out var builder)) {
                    builder = PathGeometryBuilderResolver.Resolve(materials, path.RailingsIdHash);
                    buildersByRailingIdHash.Add(path.RailingsIdHash, builder);
                }

                var surface = surfaces[path.TileY * mapWidth + path.TileX];
                builder.AddPath(path, surface, geometry, surfaceGeometry, surfaceMaterials);
                builder.AddPathRailings(path, surface, railingGeometry);
            }

            foreach (var platform in buildingPlatforms)
                woodenBuilder.AddPlatform(platform, geometry);

            geometry.EndRegion();
            surfaceGeometry.EndRegion();
            railingGeometry.EndRegion();

            supportGeometry.BeginRegion(region);
            foreach (var path in regionPaths)
                buildersByRailingIdHash[path.RailingsIdHash].AddPathSupports(
                    path, surfaces[path.TileY * mapWidth + path.TileX], occupancy, supportGeometry, supportStations);
            foreach (var platform in buildingPlatforms)
                woodenBuilder.AddPathSupports(
                    platform, surfaces[platform.TileY * mapWidth + platform.TileX], occupancy, supportGeometry, supportStations);
            supportGeometry.EndRegion();
            reportProgress?.Invoke(++completedRegions, regionCount);
        }

        return geometry.Build() with { Surfaces = surfaceGeometry.Build(), Railings = railingGeometry.Build(), Supports = supportGeometry.Build() };
    }
}

internal sealed class PathSupportStationRegistry
{
    private readonly HashSet<(Vector3 Start, Vector3 End, uint Material)> _poles = new();

    public bool TryAddPole(Vector3 start, Vector3 end, uint material) => _poles.Add((start, end, material));
}

internal sealed record PathMeshData(PathStructureVertex[] Vertices, uint[] Indices, RenderRegionIndexRange[] Regions)
{
    public PathSurfaceMeshData Surfaces { get; init; } = new(Array.Empty<PathSurfaceVertex>(), Array.Empty<uint>(), Array.Empty<RenderRegionIndexRange>());
    public PathRailingMeshData Supports { get; init; } = new(Array.Empty<PathStructureVertex>(), Array.Empty<uint>(), Array.Empty<RenderRegionIndexRange>());
    public PathRailingMeshData Railings { get; init; } = new(Array.Empty<PathStructureVertex>(), Array.Empty<uint>(), Array.Empty<RenderRegionIndexRange>());

    public PathMeshData(PathStructureVertex[] vertices, uint[] indices)
        : this(vertices, indices, Array.Empty<RenderRegionIndexRange>()) {}
}

internal sealed record PathRailingMeshData(PathStructureVertex[] Vertices, uint[] Indices, RenderRegionIndexRange[] Regions);
