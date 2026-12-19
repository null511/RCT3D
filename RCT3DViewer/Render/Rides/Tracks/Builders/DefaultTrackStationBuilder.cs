using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using System.Numerics;

namespace RCT3D.Render.Rides.Tracks.Builders;

internal sealed class DefaultTrackStationBuilder : ITrackStationBuilder
{
    private const float MetalPlatformThickness = 0.18f;
    private static readonly TrackRailSpecularData MetalPlatformSpecular = new(80, 20);
    private static readonly TrackRgba8 MetalPlatformColor = new(20, 20, 20, 255);

    private const float RiserHalfThickness = 0.1f;

    private const float WoodPlatformWidth = 0.64f;
    private const float PlatformHalfThickness = 0.10f;
    private static readonly TrackRailSpecularData WoodPlatformSpecular = new(220, 0);
    private static readonly TrackRgba8 WoodPlatformColor = new(128, 104, 55, 255);

    private const float RailingBeamHeight = 0.48f;
    private const float RailingBeamHalfSize = 0.03f;

    private const float RailingPostHeight = 0.56f;
    private const float RailingPostHalfSize = 0.03f;

    public float PlatformHeight {get; set;} = 0.5f;
    public bool HasBase {get; set;} = true;
    public bool RenderPlatform { get; set; } = true;
    public RideSupportStyle? SupportStyle { get; set; }

    public void AddStationSupports(RctTrackElementData track,
        IRideSupportMeshBuilder supportBuilder,
        RideSupportMeshGeometry geometry,
        RctTileSurfaceData surface,
        MapOccupancyMap occupancy,
        TrackRgba8 supportColor, int lod)
    {
        var topHeight = track.BaseHeight * WorldUnits.HeightPerBaseUnit;
        var lowestCorner = Math.Min(Math.Min(surface.NorthCornerHeight, surface.EastCornerHeight),
            Math.Min(surface.SouthCornerHeight, surface.WestCornerHeight));
        var supportBottom = surface.BaseZ * WorldUnits.HeightPerBaseUnit + lowestCorner * 1.5f;
        var direction = TrackCenterlineGeometry.GetDirection(track.Direction);
        var center = new Vector3((track.TileX + 0.5f) * WorldUnits.TileSize, topHeight,
            (track.TileY + 0.5f) * WorldUnits.TileSize);

        if (supportBuilder.PlacementMode == TrackSupportPlacementMode.TileBased) {
            var anchor = new TrackSupportAnchor(center, direction, track.TileX, track.TileY) { ColumnPosition = center };
            if (occupancy.TryGetHighestIntersection(track.TileX, track.TileY, supportBottom, topHeight, track, out var obstacleTop))
                anchor = anchor with { SupportBaseHeight = obstacleTop };
            supportBuilder.AddSupport(track, TrackSupportPlacement.AtTile(), anchor, geometry, surface, supportColor, 0f, lod);
            return;
        }

        var side = Vector3.Cross(Vector3.UnitY, direction);
        var offset = WorldUnits.TileSize * 0.375f;
        foreach (var sign in new[] { -1f, 1f }) {
            var position = center + side * (sign * offset);
            var u = position.X / WorldUnits.TileSize - track.TileX;
            var v = position.Z / WorldUnits.TileSize - track.TileY;
            var terrainHeight = occupancy.GetTerrainHeight(track.TileX, track.TileY, u, v);
            if (terrainHeight >= topHeight
                || !occupancy.TryResolveTrackSupportBase(track.TileX, track.TileY, position, supportBottom,
                    terrainHeight, topHeight, track, out var supportBase))
                continue;

            var anchor = new TrackSupportAnchor(position, direction, track.TileX, track.TileY) {
                ColumnPosition = position,
                SupportBaseHeight = supportBase,
            };
            supportBuilder.AddSupport(track, TrackSupportPlacement.AtTile(), anchor, geometry, surface, supportColor, 0f, lod);
        }
    }

    public void AddStationTile(
        RctTrackElementType trackType,
        int tileX,
        int tileY,
        byte direction,
        byte baseHeight,
        TrackMeshGeometry geometry,
        TrackRgba8 supportColor,
        StationSideOpenings sideOpenings)
    {
        if (!RenderPlatform || !trackType.IsStationPlatform()) return;

        var forward = TrackCenterlineGeometry.GetDirection(direction);
        var side = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, forward));
        var baseY = baseHeight * WorldUnits.HeightPerBaseUnit;
        var halfTile = WorldUnits.TileSize * 0.5f;

        var center = new Vector3(
            (tileX + 0.5f) * WorldUnits.TileSize,
            baseY,
            (tileY + 0.5f) * WorldUnits.TileSize);

        if (HasBase) {
            // metal base
            AddBox(
                geometry,
                center + Vector3.UnitY * (MetalPlatformThickness * 0.5f),
                forward,
                side,
                halfTile,
                halfTile,
                MetalPlatformThickness * 0.5f,
                MetalPlatformColor,
                MetalPlatformSpecular);
        }

        var riserTop = PlatformHeight - PlatformHalfThickness * 2f;
        var riserBottom = HasBase ? MetalPlatformThickness : 0f;
        var riserHalfHeight = (riserTop - riserBottom) * 0.5f;

        // riser left
        var leftRiserCenter = center - side * (halfTile - RiserHalfThickness);
        leftRiserCenter.Y += (riserBottom + riserTop) * 0.5f;

        AddBox(
            geometry,
            leftRiserCenter,
            forward,
            side,
            halfTile,
            RiserHalfThickness,
            riserHalfHeight,
            MetalPlatformColor,
            MetalPlatformSpecular);

        // riser right
        var rightRiserCenter = center + side * (halfTile - RiserHalfThickness);
        rightRiserCenter.Y += (riserBottom + riserTop) * 0.5f;

        AddBox(
            geometry,
            rightRiserCenter,
            forward,
            side,
            halfTile,
            RiserHalfThickness,
            riserHalfHeight,
            MetalPlatformColor,
            MetalPlatformSpecular);

        // wood left
        var leftWoodCenter = center - side * (halfTile - WoodPlatformWidth * 0.5f);
        leftWoodCenter.Y += PlatformHeight - PlatformHalfThickness;

        AddBox(
            geometry,
            leftWoodCenter,
            forward,
            side,
            halfTile,
            WoodPlatformWidth * 0.5f,
            PlatformHalfThickness,
            WoodPlatformColor,
            WoodPlatformSpecular);

        // wood right
        var rightWoodCenter = center + side * (halfTile - WoodPlatformWidth * 0.5f);
        rightWoodCenter.Y += PlatformHeight - PlatformHalfThickness;

        AddBox(
            geometry,
            rightWoodCenter,
            forward,
            side,
            halfTile,
            WoodPlatformWidth * 0.5f,
            PlatformHalfThickness,
            WoodPlatformColor,
            WoodPlatformSpecular);

        // railings
        if ((sideOpenings & StationSideOpenings.NegativeSide) == 0)
            AddSideRailing(geometry, center, forward, side, -halfTile + RailingBeamHalfSize, halfTile, supportColor);

        if ((sideOpenings & StationSideOpenings.PositiveSide) == 0)
            AddSideRailing(geometry, center, forward, side, halfTile - RailingBeamHalfSize, halfTile, supportColor);
    }

    private void AddSideRailing(
        TrackMeshGeometry geometry,
        Vector3 tileCenter,
        Vector3 forward,
        Vector3 side,
        float sideOffset,
        float halfTile,
        TrackRgba8 color)
    {
        var railCenter = tileCenter + side * sideOffset;
        railCenter.Y += PlatformHeight + RailingBeamHeight;

        // top rail
        AddBox(
            geometry,
            railCenter,
            forward,
            side,
            halfTile,
            RailingBeamHalfSize,
            RailingBeamHalfSize,
            color,
            WoodPlatformSpecular);

        //foreach (var along in new[] { -halfTile, 0.0f, halfTile }) {
        const int beamCount = 10;
        for (var i = 0; i <= beamCount; i++) {
            var along = (i / (float)beamCount - 0.5f) * halfTile*2f;

            var postCenter = tileCenter + forward * along + side * sideOffset;
            postCenter.Y += PlatformHeight + RailingPostHeight * 0.5f;

            AddBox(
                geometry,
                postCenter,
                forward,
                side,
                RailingPostHalfSize,
                RailingPostHalfSize,
                RailingPostHeight * 0.5f,
                color,
                WoodPlatformSpecular);
        }
    }

    private static void AddBox(
        TrackMeshGeometry geometry,
        Vector3 center,
        Vector3 forward,
        Vector3 side,
        float halfLength,
        float halfWidth,
        float halfHeight,
        TrackRgba8 color,
        TrackRailSpecularData specular)
    {
        var along = forward * halfLength;
        var across = side * halfWidth;
        var up = Vector3.UnitY * halfHeight;

        AddFace(geometry,
            center + along - across - up, center + along + across - up,
            center + along + across + up, center + along - across + up,
            forward, color, specular);

        AddFace(geometry,
            center - along - across - up, center - along - across + up,
            center - along + across + up, center - along + across - up,
            -forward, color, specular);

        AddFace(geometry,
            center - along + across - up, center - along + across + up,
            center + along + across + up, center + along + across - up,
            side, color, specular);

        AddFace(geometry,
            center - along - across - up, center + along - across - up,
            center + along - across + up, center - along - across + up,
            -side, color, specular);

        AddFace(geometry,
            center - along - across + up, center + along - across + up,
            center + along + across + up, center - along + across + up,
            Vector3.UnitY, color, specular);

        AddFace(geometry,
            center - along - across - up, center - along + across - up,
            center + along + across - up, center + along - across - up,
            -Vector3.UnitY, color, specular);
    }

    private static void AddFace(
        TrackMeshGeometry geometry,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 d,
        Vector3 normal,
        TrackRgba8 color,
        TrackRailSpecularData specular)
    {
        var aIndex = geometry.AddIndexedVertex(a, normal, color, specular);
        var bIndex = geometry.AddIndexedVertex(b, normal, color, specular);
        var cIndex = geometry.AddIndexedVertex(c, normal, color, specular);
        var dIndex = geometry.AddIndexedVertex(d, normal, color, specular);

        AddTriangle(geometry, aIndex, bIndex, cIndex, b - a, c - a, normal);
        AddTriangle(geometry, aIndex, cIndex, dIndex, c - a, d - a, normal);
    }

    private static void AddTriangle(
        TrackMeshGeometry geometry,
        uint a,
        uint b,
        uint c,
        Vector3 edgeAB,
        Vector3 edgeAC,
        Vector3 normal)
    {
        // The camera mirrors X, while its Vulkan Y-flip compensates for the viewport's
        // screen-space Y direction; together this makes front-face winding oppose the
        // outward object-space normals for the track pipeline's CCW front-face setting.
        if (Vector3.Dot(Vector3.Cross(edgeAB, edgeAC), normal) > 0.0f) (b, c) = (c, b);

        geometry.AddIndexedTriangle(a, b, c);
    }
}
