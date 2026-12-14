using RCT3D.Interop.Models;
using RCT3D.Render.Terrain;
using System.Numerics;

namespace RCT3D.Render.Paths.Meshing;

internal abstract class PathTypeGeometryBuilder(PathMaterialLibrary materials)
{
    private const float SurfaceBias = 0.016f;
    private const float RailHeight = 0.62f;
    private const float RailThickness = 0.045f;
    private const float RailPostHalfWidth = 0.055f;
    private const float RailingInset = (1.5f / 16f) * WorldUnits.TileSize;
    protected const float ElevatedPlatformTopOffset = 0.002f;
    private const float CornerHeightScale = 1.5f;
    protected const float HeightEpsilon = 0.0001f;

    public const byte DirectionWest = 0;
    public const byte DirectionNorth = 1;
    public const byte DirectionEast = 2;
    public const byte DirectionSouth = 3;

    private static readonly uint invisibleSurfaceIdHash = TerrainMaterialLibrary.HashObjectId("openrct2.footpath_surface.invisible");
    private static readonly uint invisibleQueueSurfaceIdHash = TerrainMaterialLibrary.HashObjectId("openrct2.footpath_surface.queue_invisible");
    private static readonly byte[] expectedSurfaceSlopeByPathDirection = [12, 9, 3, 6];

    protected PathMaterialLibrary Materials {get;} = materials;

    protected virtual bool DrawSurfaceOverPlatform(RctTilePathData path) => true;

    protected virtual float ElevatedPlatformThickness => 0.18f;

    protected virtual bool CanBuildAboveObstacles => false;

    protected virtual float GetSupportTopHeight(RctTilePathData path) =>
        GetPathHeight(path, (path.TileX + 0.5f) * WorldUnits.TileSize, (path.TileY + 0.5f) * WorldUnits.TileSize);

    public bool ShouldDrawSurface(RctTilePathData path, RctTileSurfaceData surface) =>
        !path.IsInvisible && path.SurfaceIdHash != invisibleSurfaceIdHash && path.SurfaceIdHash != invisibleQueueSurfaceIdHash
        && (DrawSurfaceOverPlatform(path) || !ShouldDrawSupports(path, surface));

    public void AddPath(RctTilePathData path, RctTileSurfaceData surface, PathMeshGeometry geometry, PathSurfaceMeshGeometry surfaceGeometry, PathSurfaceMaterials surfaceMaterials)
    {
        if (ShouldDrawSurface(path, surface))
            AddSurface(path, surfaceGeometry, surfaceMaterials.GetMaterial(path));

        if (ShouldDrawSupports(path, surface))
            AddPlatform(path, geometry);
    }

    public void AddPlatform(RctTilePathData path, PathMeshGeometry geometry) =>
        BuildElevatedPlatformSlab(path, geometry, Materials.GetLayer(path.RailingsIdHash));

    public static bool ShouldDrawRailings(PathMaterialLibrary materials, RctTilePathData path, RctTileSurfaceData surface) =>
        materials.IsVisible(path.RailingsIdHash)
        && (path.IsQueue || path.IsSloped || path.BaseZ != surface.BaseZ || surface.SlopeFlags != 0);

    public void AddPathRailings(RctTilePathData path, RctTileSurfaceData surface, PathRailingMeshGeometry geometry)
    {
        if (!ShouldDrawRailings(Materials, path, surface)) return;

        geometry.Material = Materials.GetLayer(path.RailingsIdHash);
        AddRailings(path, geometry);
    }

    public void AddPathSupports(RctTilePathData path, RctTileSurfaceData surface, MapOccupancyMap occupancy, PathRailingMeshGeometry geometry, PathSupportStationRegistry supportStations)
    {
        if (!ShouldDrawSupports(path, surface)) return;

        var bottom = surface.BaseZ * WorldUnits.HeightPerBaseUnit
            + Math.Min(Math.Min(surface.SouthCornerHeight, surface.EastCornerHeight),
                Math.Min(surface.NorthCornerHeight, surface.WestCornerHeight)) * WorldUnits.TerrainCornerHeightScale;

        var top = GetSupportTopHeight(path);
        if (top <= bottom + HeightEpsilon) return;

        float? supportBaseHeight = null;
        if (occupancy.TryGetHighestIntersection(path, bottom, top, out var highestObstacleTop)) {
            if (!CanBuildAboveObstacles) return;
            supportBaseHeight = highestObstacleTop;
        }

        geometry.Material = Materials.GetLayer(path.RailingsIdHash);
        AddSupports(path, surface, geometry, supportStations, supportBaseHeight);
    }

    private void AddRailings(RctTilePathData path, PathRailingMeshGeometry geometry)
    {
        var west = path.TileX * WorldUnits.TileSize;
        var east = (path.TileX + 1) * WorldUnits.TileSize;
        var south = path.TileY * WorldUnits.TileSize;
        var north = (path.TileY + 1) * WorldUnits.TileSize;
        var baseHeight = path.BaseZ * WorldUnits.HeightPerBaseUnit;

        if (path.IsSloped) {
            if (path.SlopeDirection is DirectionWest or DirectionEast) {
                if ((path.Edges & (1 << DirectionNorth)) == 0)
                    AddRailingEdge(path, DirectionNorth, new Vector3(west, 0, north), new Vector3(east, 0, north), baseHeight, geometry);

                if ((path.Edges & (1 << DirectionSouth)) == 0)
                    AddRailingEdge(path, DirectionSouth, new Vector3(west, 0, south), new Vector3(east, 0, south), baseHeight, geometry);
            }
            else {
                if ((path.Edges & (1 << DirectionWest)) == 0)
                    AddRailingEdge(path, DirectionWest, new Vector3(west, 0, south), new Vector3(west, 0, north), baseHeight, geometry);

                if ((path.Edges & (1 << DirectionEast)) == 0)
                    AddRailingEdge(path, DirectionEast, new Vector3(east, 0, south), new Vector3(east, 0, north), baseHeight, geometry);
            }

            return;
        }

        for (byte direction = 0; direction < 4; direction++) {
            if ((path.Edges & (1 << direction)) != 0) continue;

            switch (direction) {
                case DirectionWest:
                    AddRailingEdge(path, direction, new Vector3(west, 0, south), new Vector3(west, 0, north), baseHeight, geometry);
                    break;
                case DirectionNorth:
                    AddRailingEdge(path, direction, new Vector3(west, 0, north), new Vector3(east, 0, north), baseHeight, geometry);
                    break;
                case DirectionEast:
                    AddRailingEdge(path, direction, new Vector3(east, 0, south), new Vector3(east, 0, north), baseHeight, geometry);
                    break;
                case DirectionSouth:
                    AddRailingEdge(path, direction, new Vector3(west, 0, south), new Vector3(east, 0, south), baseHeight, geometry);
                    break;
            }
        }

        AddInnerCorner(DirectionWest, DirectionNorth, 0, new Vector3(west, baseHeight, north));
        AddInnerCorner(DirectionNorth, DirectionEast, 1, new Vector3(east, baseHeight, north));
        AddInnerCorner(DirectionEast, DirectionSouth, 2, new Vector3(east, baseHeight, south));
        AddInnerCorner(DirectionSouth, DirectionWest, 3, new Vector3(west, baseHeight, south));

        void AddInnerCorner(byte firstDirection, byte secondDirection, int cornerBit, Vector3 tileCorner)
        {
            var edges = (1 << firstDirection) | (1 << secondDirection);
            if ((path.Edges & edges) != edges || (!path.IsQueue && (path.Corners & (1 << cornerBit)) != 0)) return;
            if (!HasRailingNeighbor(path, firstDirection, secondDirection, tileCorner, geometry)
                || !HasRailingNeighbor(path, secondDirection, firstDirection, tileCorner, geometry)) return;

            var inwardX = tileCorner.X == west ? RailingInset : -RailingInset;
            var inwardZ = tileCorner.Z == south ? RailingInset : -RailingInset;
            var joint = tileCorner + new Vector3(inwardX, 0f, inwardZ);
            AddRailingCorner(joint, new Vector3(tileCorner.X, baseHeight, joint.Z),
                new Vector3(joint.X, baseHeight, tileCorner.Z), geometry);
        }
    }

    private static bool HasRailingNeighbor(RctTilePathData path, byte direction, byte exposedSide, Vector3 corner, PathRailingMeshGeometry geometry)
    {
        var x = path.TileX + (direction == DirectionWest ? -1 : direction == DirectionEast ? 1 : 0);
        var y = path.TileY + (direction == DirectionSouth ? -1 : direction == DirectionNorth ? 1 : 0);
        if (!geometry.RailingPaths.TryGetValue((x, y), out var neighbors)) return false;

        foreach (var neighbor in neighbors) {
            if ((neighbor.Edges & (1 << ((direction + 2) % 4))) == 0
                || (neighbor.Edges & (1 << exposedSide)) != 0) continue;
            if (neighbor.IsSloped && ((neighbor.SlopeDirection - exposedSide) & 1) == 0) continue;
            if (MathF.Abs(GetPathHeight(neighbor, corner.X, corner.Z) - corner.Y) <= HeightEpsilon)
                return true;
        }

        return false;
    }

    protected virtual void AddRailingCorner(Vector3 joint, Vector3 xEnd, Vector3 zEnd, PathRailingMeshGeometry geometry)
    {
        AddVerticalBeam(joint, RailPostHalfWidth, joint.Y, joint.Y + RailHeight, geometry);
        AddRailBeam(joint + Vector3.Normalize(xEnd - joint) * RailPostHalfWidth, xEnd, RailHeight, geometry);
        AddRailBeam(joint + Vector3.Normalize(zEnd - joint) * RailPostHalfWidth, zEnd, RailHeight, geometry);
    }

    protected abstract void AddSupports(
        RctTilePathData path, RctTileSurfaceData surface, PathRailingMeshGeometry geometry,
        PathSupportStationRegistry supportStations, float? supportBaseHeight);

    private void AddSurface(RctTilePathData path, PathSurfaceMeshGeometry geometry, PathSurfaceMaterial material)
    {
        var west = path.TileX * WorldUnits.TileSize;
        var east = (path.TileX + 1) * WorldUnits.TileSize;
        var south = path.TileY * WorldUnits.TileSize;
        var north = (path.TileY + 1) * WorldUnits.TileSize;

        var baseHeight = path.BaseZ * WorldUnits.HeightPerBaseUnit;

        var southWest = new Vector3(west, GetPathCornerHeight(path, true, false, baseHeight) + SurfaceBias, south);
        var southEast = new Vector3(east, GetPathCornerHeight(path, false, false, baseHeight) + SurfaceBias, south);
        var northEast = new Vector3(east, GetPathCornerHeight(path, false, true, baseHeight) + SurfaceBias, north);
        var northWest = new Vector3(west, GetPathCornerHeight(path, true, true, baseHeight) + SurfaceBias, north);

        geometry.AddTriangle(northEast, new Vector2(1, 1), southEast, new Vector2(1, 0), northWest, new Vector2(0, 1), material);
        geometry.AddTriangle(southEast, new Vector2(1, 0), southWest, new Vector2(0, 0), northWest, new Vector2(0, 1), material);
    }

    private void BuildElevatedPlatformSlab(RctTilePathData path, PathMeshGeometry geometry, uint material)
    {
        var west = path.TileX * WorldUnits.TileSize;
        var east = (path.TileX + 1) * WorldUnits.TileSize;
        var south = path.TileY * WorldUnits.TileSize;
        var north = (path.TileY + 1) * WorldUnits.TileSize;

        var baseHeight = path.BaseZ * WorldUnits.HeightPerBaseUnit;
        var topOffset = ElevatedPlatformTopOffset;

        var topSouthWest = new Vector3(west, GetPathCornerHeight(path, true, false, baseHeight) + topOffset, south);
        var topSouthEast = new Vector3(east, GetPathCornerHeight(path, false, false, baseHeight) + topOffset, south);
        var topNorthEast = new Vector3(east, GetPathCornerHeight(path, false, true, baseHeight) + topOffset, north);
        var topNorthWest = new Vector3(west, GetPathCornerHeight(path, true, true, baseHeight) + topOffset, north);

        var bottomSouthWest = topSouthWest - Vector3.UnitY * ElevatedPlatformThickness;
        var bottomSouthEast = topSouthEast - Vector3.UnitY * ElevatedPlatformThickness;
        var bottomNorthEast = topNorthEast - Vector3.UnitY * ElevatedPlatformThickness;
        var bottomNorthWest = topNorthWest - Vector3.UnitY * ElevatedPlatformThickness;

        var center = (topSouthWest + topSouthEast + topNorthEast + topNorthWest
            + bottomSouthWest + bottomSouthEast + bottomNorthEast + bottomNorthWest) / 8.0f;

        var topLeft = new Vector2(0f, 0f);
        var topRight = new Vector2(1f, 0f);
        var bottomRight = new Vector2(1f, 0.5f);
        var bottomLeft = new Vector2(0f, 0.5f);

        var rotateSurface = path.IsSloped
            ? path.SlopeDirection is DirectionWest or DirectionEast
            : path.SupportOrientation == RctPathSupportOrientation.NorthEastSouthWest;

        if (rotateSurface)
            (topLeft, topRight, bottomRight, bottomLeft) = (bottomLeft, topLeft, topRight, bottomRight);

        var eastWestRow = rotateSurface ? 66f : 74f;
        var northSouthRow = rotateSurface ? 74f : 66f;
        var eastWestTopLeft = new Vector2(0f, eastWestRow / 128f);
        var eastWestTopRight = new Vector2(1f, eastWestRow / 128f);
        var eastWestBottomRight = new Vector2(1f, (eastWestRow + 4f) / 128f);
        var eastWestBottomLeft = new Vector2(0f, (eastWestRow + 4f) / 128f);
        var northSouthTopLeft = new Vector2(0f, northSouthRow / 128f);
        var northSouthTopRight = new Vector2(1f, northSouthRow / 128f);
        var northSouthBottomRight = new Vector2(1f, (northSouthRow + 4f) / 128f);
        var northSouthBottomLeft = new Vector2(0f, (northSouthRow + 4f) / 128f);

        geometry.AddPrismFace(topSouthWest, topSouthEast, topNorthEast, topNorthWest, center, material, topLeft, topRight, bottomRight, bottomLeft);
        geometry.AddPrismFace(bottomSouthWest, bottomNorthWest, bottomNorthEast, bottomSouthEast, center, material, topLeft, bottomLeft, bottomRight, topRight);
        geometry.AddPrismFace(topSouthWest, topNorthWest, bottomNorthWest, bottomSouthWest, center, material, eastWestTopLeft, eastWestTopRight, eastWestBottomRight, eastWestBottomLeft);
        geometry.AddPrismFace(topSouthEast, bottomSouthEast, bottomNorthEast, topNorthEast, center, material, eastWestTopRight, eastWestBottomRight, eastWestBottomLeft, eastWestTopLeft);
        geometry.AddPrismFace(topSouthWest, bottomSouthWest, bottomSouthEast, topSouthEast, center, material, northSouthTopRight, northSouthBottomRight, northSouthBottomLeft, northSouthTopLeft);
        geometry.AddPrismFace(topNorthWest, topNorthEast, bottomNorthEast, bottomNorthWest, center, material, northSouthTopLeft, northSouthTopRight, northSouthBottomRight, northSouthBottomLeft);
    }

    protected abstract void AddRailingEdge(RctTilePathData path, byte direction, Vector3 start, Vector3 end, float baseHeight, PathRailingMeshGeometry geometry);

    protected static void BuildRailingEdge(RctTilePathData path, byte direction, Vector3 start, Vector3 end, float baseHeight, int postCount, PathRailingMeshGeometry geometry)
    {
        if (!PrepareRailingEdge(path, direction, ref start, ref end, baseHeight)) return;

        for (var index = 0; index < postCount; index++) {
            if (direction is DirectionNorth or DirectionSouth
                && ((index == 0 && HasOuterCorner(path, direction, true))
                    || (index == postCount - 1 && HasOuterCorner(path, direction, false)))) continue;

            var ratio = postCount == 1 ? 0.5f : (float)index / (postCount - 1);
            var post = Vector3.Lerp(start, end, ratio);
            AddVerticalBeam(post, RailPostHalfWidth, post.Y, post.Y + RailHeight, geometry);
        }

        var along = Vector3.Normalize(end - start);
        if (HasOuterCorner(path, direction, true)) start += along * RailPostHalfWidth;
        if (HasOuterCorner(path, direction, false)) end -= along * RailPostHalfWidth;
        AddRailBeam(start, end, RailHeight, geometry);
    }

    protected static bool PrepareRailingEdge(RctTilePathData path, byte direction, ref Vector3 start, ref Vector3 end, float baseHeight)
    {
        var inward = direction switch {
            DirectionWest => Vector3.UnitX,
            DirectionNorth => -Vector3.UnitZ,
            DirectionEast => -Vector3.UnitX,
            DirectionSouth => Vector3.UnitZ,
            _ => throw new ArgumentOutOfRangeException(nameof(direction)),
        };
        start += inward * RailingInset;
        end += inward * RailingInset;

        var along = Vector3.Normalize(end - start);
        if (HasOuterCorner(path, direction, true)) start += along * RailingInset;
        if (HasOuterCorner(path, direction, false)) end -= along * RailingInset;
        if (Vector3.Dot(end - start, along) <= HeightEpsilon) return false;

        start.Y = GetPathHeight(path, start.X, start.Z);
        end.Y = GetPathHeight(path, end.X, end.Z);
        return true;
    }

    protected static void TrimOuterCornerRail(RctTilePathData path, byte direction, ref Vector3 start, ref Vector3 end, float width)
    {
        if (direction is not (DirectionNorth or DirectionSouth)) return;
        var along = Vector3.Normalize(end - start);
        if (HasOuterCorner(path, direction, true)) start += along * width;
        if (HasOuterCorner(path, direction, false)) end -= along * width;
    }

    private static bool HasOuterCorner(RctTilePathData path, byte direction, bool atStart)
    {
        if (path.IsSloped) return false;
        var corner = CornerBitForEdge(direction, atStart);
        var otherDirection = corner == direction ? (direction + 1) % 4 : (direction + 3) % 4;
        return (path.Edges & (1 << otherDirection)) == 0;
    }

    private static int CornerBitForEdge(byte direction, bool atStart)
    {
        return (direction, atStart) switch {
            (DirectionWest, true) => 3,
            (DirectionWest, false) => 0,
            (DirectionNorth, true) => 0,
            (DirectionNorth, false) => 1,
            (DirectionEast, true) => 2,
            (DirectionEast, false) => 1,
            (DirectionSouth, true) => 3,
            (DirectionSouth, false) => 2,
            _ => 0,
        };
    }

    private static void AddRailBeam(Vector3 start, Vector3 end, float height, IPathGeometryWriter geometry)
    {
        start.Y += height;
        end.Y += height;
        AddBeam(start, end, RailThickness, 0, geometry);
    }

    protected static void AddBeam(Vector3 start, Vector3 end, float halfWidth, uint material, IPathGeometryWriter geometry)
    {
        var axis = end - start;
        if (axis.LengthSquared() < 0.0001f) {
            var center = start;
            start = center - Vector3.UnitY * (RailHeight * 0.5f);
            end = center + Vector3.UnitY * (RailHeight * 0.5f);
            axis = end - start;
        }

        axis = Vector3.Normalize(axis);
        var side = Vector3.Cross(Vector3.UnitY, axis);
        side = side.LengthSquared() < 0.0001f ? Vector3.UnitX : Vector3.Normalize(side);
        var up = Vector3.Normalize(Vector3.Cross(axis, side));

        Span<Vector3> crossSection = stackalloc Vector3[4] {
            -side * halfWidth - up * halfWidth,
            side * halfWidth - up * halfWidth,
            side * halfWidth + up * halfWidth,
            -side * halfWidth + up * halfWidth,
        };

        Span<Vector3> points = stackalloc Vector3[8];
        for (var i = 0; i < 4; i++) {
            points[i] = start + crossSection[i];
            points[i + 4] = end + crossSection[i];
        }

        var centerPoint = (start + end) * 0.5f;
        geometry.AddPrismFace(points[0], points[1], points[5], points[4], centerPoint, material);
        geometry.AddPrismFace(points[1], points[2], points[6], points[5], centerPoint, material);
        geometry.AddPrismFace(points[2], points[3], points[7], points[6], centerPoint, material);
        geometry.AddPrismFace(points[3], points[0], points[4], points[7], centerPoint, material);
        geometry.AddPrismFace(points[0], points[3], points[2], points[1], centerPoint, material);
        geometry.AddPrismFace(points[4], points[5], points[6], points[7], centerPoint, material);
    }

    private static void AddVerticalBeam(Vector3 center, float halfWidth, float bottom, float top, IPathGeometryWriter geometry)
    {
        AddBox(new Vector3(center.X, bottom, center.Z), halfWidth, top, 0, geometry);
    }

    protected static void AddBox(Vector3 centerAtBottom, float halfWidth, float top, uint material, IPathGeometryWriter geometry)
    {
        var bottom = centerAtBottom.Y;
        if (top <= bottom + HeightEpsilon) return;

        var minX = centerAtBottom.X - halfWidth;
        var maxX = centerAtBottom.X + halfWidth;
        var minZ = centerAtBottom.Z - halfWidth;
        var maxZ = centerAtBottom.Z + halfWidth;
        var low = new Vector3(minX, bottom, minZ);
        var high = new Vector3(maxX, top, maxZ);
        var center = (low + high) * 0.5f;

        geometry.AddPrismFace(new(minX, bottom, minZ), new(maxX, bottom, minZ), new(maxX, top, minZ), new(minX, top, minZ), center, material);
        geometry.AddPrismFace(new(maxX, bottom, minZ), new(maxX, bottom, maxZ), new(maxX, top, maxZ), new(maxX, top, minZ), center, material);
        geometry.AddPrismFace(new(maxX, bottom, maxZ), new(minX, bottom, maxZ), new(minX, top, maxZ), new(maxX, top, maxZ), center, material);
        geometry.AddPrismFace(new(minX, bottom, maxZ), new(minX, bottom, minZ), new(minX, top, minZ), new(minX, top, maxZ), center, material);
        geometry.AddPrismFace(new(minX, bottom, minZ), new(minX, bottom, maxZ), new(maxX, bottom, maxZ), new(maxX, bottom, minZ), center, material);
        geometry.AddPrismFace(new(minX, top, minZ), new(maxX, top, minZ), new(maxX, top, maxZ), new(minX, top, maxZ), center, material);
    }

    private static bool ShouldDrawSupports(RctTilePathData path, RctTileSurfaceData surface)
    {
        if (surface.BaseZ < path.BaseZ) return true;
        if (surface.BaseZ > path.BaseZ) return false;
        if (!path.IsSloped) return surface.SlopeFlags != 0;
        
        return path.SlopeDirection <= DirectionSouth && surface.SlopeFlags != expectedSurfaceSlopeByPathDirection[path.SlopeDirection];
    }

    protected static float GetPathHeight(RctTilePathData path, float worldX, float worldZ)
    {
        var baseHeight = path.BaseZ * WorldUnits.HeightPerBaseUnit;

        return InterpolateTileHeight(
            (worldX - path.TileX * WorldUnits.TileSize) / WorldUnits.TileSize,
            (worldZ - path.TileY * WorldUnits.TileSize) / WorldUnits.TileSize,
            GetPathCornerHeight(path, false, true, baseHeight),
            GetPathCornerHeight(path, false, false, baseHeight),
            GetPathCornerHeight(path, true, false, baseHeight),
            GetPathCornerHeight(path, true, true, baseHeight));
    }

    private static float GetPathCornerHeight(RctTilePathData path, bool west, bool north, float baseHeight)
    {
        if (!path.IsSloped) return baseHeight;

        var uphill = path.SlopeDirection switch {
            DirectionWest => west,
            DirectionNorth => north,
            DirectionEast => !west,
            DirectionSouth => !north,
            _ => false,
        };

        return baseHeight + (uphill ? 2.0f * WorldUnits.HeightPerBaseUnit : 0.0f);
    }

    protected static float GetSurfaceHeight(RctTileSurfaceData surface, int tileX, int tileY, float worldX, float worldZ)
    {
        var baseHeight = surface.BaseZ * WorldUnits.HeightPerBaseUnit;

        return InterpolateTileHeight(
            (worldX - tileX * WorldUnits.TileSize) / WorldUnits.TileSize,
            (worldZ - tileY * WorldUnits.TileSize) / WorldUnits.TileSize,
            baseHeight + surface.NorthCornerHeight * CornerHeightScale,
            baseHeight + surface.EastCornerHeight * CornerHeightScale,
            baseHeight + surface.SouthCornerHeight * CornerHeightScale,
            baseHeight + surface.WestCornerHeight * CornerHeightScale);
    }

    private static float InterpolateTileHeight(float x, float z, float northEast, float southEast, float southWest, float northWest)
    {
        if (x + z >= 1.0f) {
            return northEast * (x + z - 1.0f) + southEast * (1.0f - z) + northWest * (1.0f - x);
        }

        return southEast * x + southWest * (1.0f - x - z) + northWest * z;
    }
}
