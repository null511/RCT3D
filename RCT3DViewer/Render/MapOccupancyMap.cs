using RCT3D.Interop.Models;
using RCT3D.Render.Terrain;
using System.Numerics;

namespace RCT3D.Render;

internal sealed class MapOccupancyMap
{
    private readonly RctTileSurfaceData[] terrainSurfaces;
    private readonly Dictionary<(int TileX, int TileY), List<OccupiedObject>> occupiedByTile = new();
    private readonly Dictionary<RctTrackElementData, Vector3[][]> trackCenterlines = new();

    public int Width { get; }
    public int Height { get; }
    public IEnumerable<RouteTileOccupancy> RouteTiles => EnumerateRouteTiles();


    public MapOccupancyMap(ReadOnlySpan<RctTileSurfaceData> surfaces, int width, int height)
    {
        if (width <= 0 || height <= 0 || surfaces.Length < checked(width * height))
            throw new ArgumentOutOfRangeException(nameof(width));

        Width = width;
        Height = height;
        terrainSurfaces = surfaces[..checked(width * height)].ToArray();
    }

    public void AddPath(in RctTilePathData path)
    {
        var baseHeight = path.BaseZ * WorldUnits.HeightPerBaseUnit;
        var topHeight = path.ClearanceHeight * WorldUnits.HeightPerBaseUnit;
        Add(path.TileX, path.TileY, baseHeight, topHeight, null, true, false, 0, 0, path.Edges, 0, path);
    }

    public void AddObstacle(in RctTileObstacleData obstacle) =>
        Add(obstacle.TileX, obstacle.TileY,
            obstacle.BaseHeight * WorldUnits.HeightPerBaseUnit,
            obstacle.ClearanceHeight * WorldUnits.HeightPerBaseUnit,
            null, false, false, 0, 0, 0, 0, obstacle: obstacle);

    public void AddTrack(in RctTrackElementData track)
    {
        var bottomHeight = track.BaseHeight * WorldUnits.HeightPerBaseUnit;
        var topHeight = track.ClearanceHeight * WorldUnits.HeightPerBaseUnit;

        Add(track.TileX, track.TileY, bottomHeight, topHeight, track, true, true, track.Direction,
            track.TunnelSideMask, track.ConnectionSideMask, track.RideId);
    }

    public float GetTerrainHeight(int tileX, int tileY, float tileU, float tileV)
    {
        if ((uint)tileX >= (uint)Width || (uint)tileY >= (uint)Height)
            throw new ArgumentOutOfRangeException(nameof(tileX));

        return TerrainSurfaceSampler.GetHeight(terrainSurfaces[tileY * Width + tileX], tileU, tileV);
    }

    public bool IsTerrainAbove(int tileX, int tileY, float tileU, float tileV, float height) =>
        GetTerrainHeight(tileX, tileY, tileU, tileV) > height;

    public void AddTrackCenterlines(RctTrackElementData track, Vector3[][] paths) =>
        trackCenterlines[track] = paths;

    public IEnumerable<Vector3> GetTrackSurfaceCrossings(RouteTileOccupancy route)
    {
        if (route.TrackElement is not { } track || !trackCenterlines.TryGetValue(track, out var paths))
            yield break;

        var surface = terrainSurfaces[route.TileY * Width + route.TileX];
        TerrainSurfaceSampler.GetCornerHeights(surface, out var north, out var east, out var south, out var west);
        var flip = TerrainSurfaceSampler.ShouldFlipDiagonal(north, east, south, west);

        foreach (var points in paths)
        for (var index = 1; index < points.Length; index++) {
            var first = points[index - 1];
            var delta = points[index] - first;
            var u = first.X / WorldUnits.TileSize - route.TileX;
            var v = first.Z / WorldUnits.TileSize - route.TileY;
            var du = delta.X / WorldUnits.TileSize;
            var dv = delta.Z / WorldUnits.TileSize;
            var begin = 0.0f;
            var end = 1.0f;

            if (!ClipInterval(u, du, ref begin, ref end) || !ClipInterval(v, dv, ref begin, ref end))
                continue;

            var diagonalStart = flip ? u - v : u + v - 1.0f;
            var diagonalDelta = flip ? du - dv : du + dv;
            var split = MathF.Abs(diagonalDelta) > 0.00001f ? -diagonalStart / diagonalDelta : begin;
            var breaks = split > begin && split < end ? new[] { begin, split, end } : new[] { begin, end };

            for (var part = 1; part < breaks.Length; part++) {
                var a = breaks[part - 1];
                var b = breaks[part];

                var heightA = first.Y + delta.Y * a - TerrainSurfaceSampler.GetHeight(surface,
                    Math.Clamp(u + du * a, 0.0f, 1.0f), Math.Clamp(v + dv * a, 0.0f, 1.0f));

                var heightB = first.Y + delta.Y * b - TerrainSurfaceSampler.GetHeight(surface,
                    Math.Clamp(u + du * b, 0.0f, 1.0f), Math.Clamp(v + dv * b, 0.0f, 1.0f));

                if (MathF.Abs(heightA - heightB) < 0.00001f || heightA * heightB > 0.0f)
                    continue;

                var amount = a + (b - a) * heightA / (heightA - heightB);
                var crossing = first + delta * amount;

                if (crossing.Y < route.FloorHeight || crossing.Y > route.ClearanceHeight)
                    continue;

                // Confirm a crossing, not a tangent touch at a polyline vertex or terrain diagonal.
                var before = amount > 0.00001f ? first + delta * MathF.Max(0.0f, amount - 0.001f)
                    : index > 1 ? Vector3.Lerp(first, points[index - 2], 0.001f) : first;

                var after = amount < 0.99999f ? first + delta * MathF.Min(1.0f, amount + 0.001f)
                    : index + 1 < points.Length ? Vector3.Lerp(points[index], points[index + 1], 0.001f) : points[index];

                if (TryGetSurfaceDistance(before, out var beforeDistance)
                    && TryGetSurfaceDistance(after, out var afterDistance)
                    && beforeDistance * afterDistance < 0.0f)
                    yield return crossing;
            }
        }
    }

    private bool TryGetSurfaceDistance(Vector3 point, out float distance)
    {
        var x = (int)MathF.Floor(point.X / WorldUnits.TileSize);
        var y = (int)MathF.Floor(point.Z / WorldUnits.TileSize);
        distance = 0.0f;

        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return false;

        distance = point.Y - GetTerrainHeight(x, y,
            point.X / WorldUnits.TileSize - x, point.Z / WorldUnits.TileSize - y);

        return true;
    }

    private static bool ClipInterval(float origin, float delta, ref float begin, ref float end)
    {
        if (MathF.Abs(delta) < 0.00001f) return origin >= 0.0f && origin <= 1.0f;

        var first = -origin / delta;
        var second = (1.0f - origin) / delta;
        begin = MathF.Max(begin, MathF.Min(first, second));
        end = MathF.Min(end, MathF.Max(first, second));
        return begin < end;
    }

    public IEnumerable<Vector3> GetTrackEdgeCrossings(RouteTileOccupancy route, TerrainSide side)
    {
        if (route.TrackElement is not { } track || !trackCenterlines.TryGetValue(track, out var paths))
            yield break;

        var xAxis = side is TerrainSide.West or TerrainSide.East;
        var edge = (xAxis ? route.TileX + (side == TerrainSide.East ? 1 : 0)
            : route.TileY + (side == TerrainSide.North ? 1 : 0)) * WorldUnits.TileSize;
        var start = (xAxis ? route.TileY : route.TileX) * WorldUnits.TileSize;

        foreach (var points in paths)
        for (var index = 1; index < points.Length; index++) {
            var first = points[index - 1];
            var second = points[index];
            var firstAxis = xAxis ? first.X : first.Z;
            var delta = (xAxis ? second.X : second.Z) - firstAxis;
            if (MathF.Abs(delta) < 0.00001f) continue;
            var amount = (edge - firstAxis) / delta;
            if (amount < -0.00001f || amount > 1.00001f) continue;
            var crossing = Vector3.Lerp(first, second, Math.Clamp(amount, 0.0f, 1.0f));
            var along = xAxis ? crossing.Z : crossing.X;
            if (along > start && along < start + WorldUnits.TileSize
                && crossing.Y >= route.FloorHeight && crossing.Y <= route.ClearanceHeight)
                yield return crossing;
        }
    }

    public bool TryGetHighestIntersection(
        int tileX,
        int tileY,
        float supportBottom,
        float supportTop,
        RctTrackElementData? hostTrack,
        out float highestObjectTop)
        => TryGetHighestIntersection(tileX, tileY, supportBottom, supportTop, hostTrack, null, out highestObjectTop);

    public bool TryGetHighestIntersection(
        in RctTilePathData hostPath,
        float supportBottom,
        float supportTop,
        out float highestObjectTop)
        => TryGetHighestIntersection(hostPath.TileX, hostPath.TileY, supportBottom, supportTop, null, hostPath, out highestObjectTop);

    private bool TryGetHighestIntersection(
        int tileX,
        int tileY,
        float supportBottom,
        float supportTop,
        RctTrackElementData? hostTrack,
        RctTilePathData? hostPath,
        out float highestObjectTop)
    {
        highestObjectTop = float.NegativeInfinity;
        if (!occupiedByTile.TryGetValue((tileX, tileY), out var occupiedObjects))
            return false;

        foreach (var occupiedObject in occupiedObjects) {
            if (hostTrack.HasValue && occupiedObject.TrackElement is { } track && track.Equals(hostTrack.Value))
                continue;

            if (hostPath.HasValue && occupiedObject.PathElement is { } path && path.Equals(hostPath.Value))
                continue;

            if (occupiedObject.TopHeight < supportBottom || occupiedObject.BottomHeight > supportTop)
                continue;

            highestObjectTop = MathF.Max(highestObjectTop, occupiedObject.TopHeight);
        }

        return !float.IsNegativeInfinity(highestObjectTop);
    }

    public bool TryResolveTrackSupportBase(
        int tileX, int tileY, Vector3 columnPosition, float supportBottom, float terrainHeight, float supportTop,
        in RctTrackElementData hostTrack, out float? sceneryBaseHeight)
    {
        sceneryBaseHeight = null;
        if (!occupiedByTile.TryGetValue((tileX, tileY), out var occupiedObjects))
            return true;

        var u = columnPosition.X / WorldUnits.TileSize - tileX;
        var v = columnPosition.Z / WorldUnits.TileSize - tileY;
        var bottom = terrainHeight;
        foreach (var item in occupiedObjects) {
            if (item.Obstacle is not { } obstacle || !CanSupportColumn(obstacle, u, v))
                continue;

            var height = obstacle.SupportZ * WorldUnits.NativeUnit;
            if (height > bottom && height < supportTop) {
                bottom = height;
                sceneryBaseHeight = height;
            }
        }

        bottom = sceneryBaseHeight ?? supportBottom;
        foreach (var item in occupiedObjects) {
            if (item.TrackElement is { } track && track.Equals(hostTrack))
                continue;

            if (item.Obstacle is { } obstacle) {
                if (obstacle.Kind == RctObstacleKind.Wall
                    || (obstacle.Kind == RctObstacleKind.SmallScenery
                        && (obstacle.SceneryFlags & RctSceneryFlags.OccupiesFullTile) == 0))
                    continue;

                if (sceneryBaseHeight.HasValue && CanSupportColumn(obstacle, u, v)
                    && obstacle.SupportZ * WorldUnits.NativeUnit <= bottom)
                    continue;
            }

            if (item.TopHeight < bottom || item.BottomHeight > supportTop
                || (sceneryBaseHeight.HasValue && item.TopHeight == bottom))
                continue;

            return false;
        }

        return true;
    }

    private static bool CanSupportColumn(in RctTileObstacleData obstacle, float u, float v)
    {
        if ((obstacle.SceneryFlags & RctSceneryFlags.AllowSupportsAbove) == 0
            || (obstacle.Kind == RctObstacleKind.SmallScenery
                && (obstacle.SceneryFlags & RctSceneryFlags.OccupiesFullTile) == 0))
            return false;

        var quadrant = u >= 0.5f ? (v < 0.5f ? 2 : 1) : (v < 0.5f ? 4 : 8);
        if ((obstacle.OccupiedQuadrants & quadrant) == 0)
            return false;

        // OpenRCT2's centre-only segment is approximated by the nearest of its 4, 16 and 28 unit support positions.
        if (obstacle.Kind == RctObstacleKind.SmallScenery
            && (obstacle.SceneryFlags & RctSceneryFlags.VOffsetCentre) == 0)
            return u >= 10.0f / 32.0f && u <= 22.0f / 32.0f
                && v >= 10.0f / 32.0f && v <= 22.0f / 32.0f;

        return true;
    }

    private void Add(
        int tileX,
        int tileY,
        float bottomHeight,
        float topHeight,
        RctTrackElementData? trackElement,
        bool isRoute,
        bool isTrack,
        byte direction,
        byte tunnelSideMask,
        byte connectionSideMask,
        ushort rideId,
        RctTilePathData? pathElement = null,
        RctTileObstacleData? obstacle = null)
    {
        if ((uint)tileX >= (uint)Width || (uint)tileY >= (uint)Height)
            throw new ArgumentOutOfRangeException(nameof(tileX));

        if (!float.IsFinite(bottomHeight) || !float.IsFinite(topHeight) || topHeight < bottomHeight)
            throw new ArgumentOutOfRangeException(nameof(topHeight));

        if (!occupiedByTile.TryGetValue((tileX, tileY), out var occupiedObjects)) {
            occupiedObjects = new List<OccupiedObject>();
            occupiedByTile.Add((tileX, tileY), occupiedObjects);
        }

        occupiedObjects.Add(new OccupiedObject(
            bottomHeight, topHeight, trackElement, pathElement, isRoute, isTrack, direction, tunnelSideMask, connectionSideMask, rideId,
            obstacle));
    }

    private IEnumerable<RouteTileOccupancy> EnumerateRouteTiles()
    {
        var routeId = 0;

        foreach (var (tile, objects) in occupiedByTile)
        foreach (var item in objects) {
            if (!item.IsRoute)
                continue;

            yield return new RouteTileOccupancy(
                routeId++, tile.TileX, tile.TileY, item.BottomHeight, item.TopHeight,
                item.IsTrack, item.Direction, item.TunnelSideMask, item.ConnectionSideMask, item.RideId, item.TrackElement);
        }
    }

    private readonly record struct OccupiedObject(
        float BottomHeight,
        float TopHeight,
        RctTrackElementData? TrackElement,
        RctTilePathData? PathElement,
        bool IsRoute,
        bool IsTrack,
        byte Direction,
        byte TunnelSideMask,
        byte ConnectionSideMask,
        ushort RideId,
        RctTileObstacleData? Obstacle);
}

internal readonly record struct RouteTileOccupancy(
    int RouteId,
    int TileX,
    int TileY,
    float FloorHeight,
    float ClearanceHeight,
    bool IsTrack,
    byte Direction,
    byte TunnelSideMask,
    byte ConnectionSideMask,
    ushort RideId,
    RctTrackElementData? TrackElement);
