using RCT3D.Interop.Models;
using RCT3D.Render.Paths.Meshing;
using System.Numerics;

namespace RCT3D.Render.Paths.Builders;

internal abstract class BambooPathGeometryBuilder(PathMaterialLibrary materials) : PathTypeGeometryBuilder(materials)
{
    private const float SupportHalfWidth = 0.075f;

    private const int RailingRadialSegments = 5;
    private const int SupportRadialSegments = 6;

    private const float RailHeight = 0.62f;
    private const float RailRadius = 0.045f;
    private const float PostRadius = 0.055f;

    protected override float ElevatedPlatformThickness => 0.06f;

    protected override bool DrawSurfaceOverPlatform(RctTilePathData path) => path.IsQueue;


    protected override float GetSupportTopHeight(RctTilePathData path)
    {
        GetSupportPositions(path, out var first, out var second);

        var height1 = GetPathHeight(path, first.X, first.Y);
        var height2 = GetPathHeight(path, second.X, second.Y);
        return MathF.Max(height1, height2) - ElevatedPlatformThickness;
    }

    protected override void AddRailingEdge(RctTilePathData path, byte direction, Vector3 start, Vector3 end, float baseHeight, PathRailingMeshGeometry geometry)
    {
        if (!PrepareRailingEdge(path, direction, ref start, ref end, baseHeight)) return;

        var bottomOffset = Vector3.UnitY * ElevatedPlatformThickness;
        var topOffset = Vector3.UnitY * RailHeight;

        for (var index = 1; index < 6; index += 2) {
            var post = Vector3.Lerp(start, end, index / 6f);
            RoundPoleMeshBuilder.Build(post - bottomOffset, post + topOffset, PostRadius, RailingRadialSegments, 0, geometry);
        }

        TrimOuterCornerRail(path, direction, ref start, ref end, RailRadius);
        RoundPoleMeshBuilder.Build(start + topOffset, end + topOffset, RailRadius, RailingRadialSegments, 0, geometry);
        RoundPoleMeshBuilder.Build(start + topOffset / 3.0f, end + topOffset / 3.0f, RailRadius, RailingRadialSegments, 0, geometry);
    }

    protected override void AddRailingCorner(Vector3 joint, Vector3 xEnd, Vector3 zEnd, PathRailingMeshGeometry geometry)
    {
        var topOffset = Vector3.UnitY * RailHeight;
        RoundPoleMeshBuilder.Build(joint - Vector3.UnitY * ElevatedPlatformThickness, joint + topOffset,
            PostRadius, RailingRadialSegments, 0, geometry);
        var xStart = joint + Vector3.Normalize(xEnd - joint) * PostRadius;
        var zStart = joint + Vector3.Normalize(zEnd - joint) * PostRadius;
        RoundPoleMeshBuilder.Build(xStart + topOffset, xEnd + topOffset, RailRadius, RailingRadialSegments, 0, geometry);
        RoundPoleMeshBuilder.Build(zStart + topOffset, zEnd + topOffset, RailRadius, RailingRadialSegments, 0, geometry);
        RoundPoleMeshBuilder.Build(xStart + topOffset / 3f, xEnd + topOffset / 3f, RailRadius, RailingRadialSegments, 0, geometry);
        RoundPoleMeshBuilder.Build(zStart + topOffset / 3f, zEnd + topOffset / 3f, RailRadius, RailingRadialSegments, 0, geometry);
    }

    protected override void AddSupports(
        RctTilePathData path, RctTileSurfaceData surface, PathRailingMeshGeometry geometry,
        PathSupportStationRegistry supportStations, float? supportBaseHeight)
    {
        GetSupportPositions(path, out var first, out var second);

        AddSupportPole(path, surface, first, geometry, supportStations);
        AddSupportPole(path, surface, second, geometry, supportStations);
    }

    private static void GetSupportPositions(RctTilePathData path, out Vector2 first, out Vector2 second)
    {
        var center = new Vector2((path.TileX + 0.5f) * WorldUnits.TileSize, (path.TileY + 0.5f) * WorldUnits.TileSize);

        const float SupportOffset = 0.4f * WorldUnits.TileSize;

        var offset = path.SupportOrientation == RctPathSupportOrientation.NorthWestSouthEast
            ? new Vector2(SupportOffset, 0f)
            : new Vector2(0f, SupportOffset);

        first = center - offset;
        second = center + offset;
    }

    private void AddSupportPole(
        RctTilePathData path, RctTileSurfaceData surface, Vector2 position,
        PathRailingMeshGeometry geometry, PathSupportStationRegistry supportStations)
    {
        var bottom = GetSurfaceHeight(surface, path.TileX, path.TileY, position.X, position.Y);
        var top = GetPathHeight(path, position.X, position.Y) - ElevatedPlatformThickness;
        if (top <= bottom + HeightEpsilon) return;

        var start = new Vector3(position.X, bottom, position.Y);
        var end = new Vector3(position.X, top, position.Y);

        if (supportStations.TryAddPole(start, end, geometry.Material))
            RoundPoleMeshBuilder.Build(start, end, SupportHalfWidth, SupportRadialSegments, 0, geometry);
    }
}
