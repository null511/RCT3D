using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Terrain;
using System.Numerics;

namespace RCT3D.Render.Rides.Supports.Builders;

internal sealed class MetalTubesInvertedSupportMeshBuilder : IRideSupportMeshBuilder
{
    private const float FootingHalfWidth = 0.20f;
    private const float FootingHalfHeight = 0.24f;

    private const float PlateHalfWidth = 0.13f;
    private const float PlateHalfHeight = 0.025f;

    private const float PillarRadius = 0.10f;
    private const float PillarTopOffset = 0.08f;

    private const float SupportSurfaceOffset = -0.2f;

    private static readonly TrackRailSpecularData supportSpecular = new(150, 190);
    private static readonly TrackRailSpecularData concreteSpecular = new(220, 0);
    private static readonly TrackRgba8 footingColor = new(160, 160, 160, 255);

    public TrackSupportPlacementMode PlacementMode => TrackSupportPlacementMode.TrackBased;

    public void AddSupport(RctTrackElementData track,
        TrackSupportPlacement placement,
        TrackSupportAnchor anchor,
        RideSupportMeshGeometry geometry,
        RctTileSurfaceData surface,
        TrackRgba8 color,
        float trackHeightOffset, int lod)
    {
        var worldX = anchor.ColumnPosition.X;
        var worldZ = anchor.ColumnPosition.Z;
        var groundHeight = anchor.SupportBaseHeight
            ?? TileSurfaceHeight.GetHeight(surface, anchor.SurfaceTileX, anchor.SurfaceTileY, worldX, worldZ) + SupportSurfaceOffset;

        var topHeight = anchor.Position.Y
            + placement.HeightExtra * WorldUnits.HeightPerBaseUnit / 8.0f
            + trackHeightOffset;

        var footingHeight = FootingHalfHeight * 2.0f;
        var plateHeight = PlateHalfHeight * 2.0f;
        var pillarBottom = groundHeight + footingHeight + plateHeight;
        var pillarTop = topHeight - PillarTopOffset;
        if (pillarTop <= pillarBottom) return;

        if (lod < 2) {
            var footingCenter = new Vector3(worldX, groundHeight + FootingHalfHeight, worldZ);

            geometry.AddBox(
                footingCenter,
                new Vector3(FootingHalfWidth, FootingHalfHeight, FootingHalfWidth),
                footingColor,
                concreteSpecular);

            var plateCenter = new Vector3(worldX, groundHeight + footingHeight + PlateHalfHeight, worldZ);

            geometry.AddBox(
                plateCenter,
                new Vector3(PlateHalfWidth, PlateHalfHeight, PlateHalfWidth),
                color,
                supportSpecular);
        }

        var sideCount = Math.Max(6 - lod, 4);

        geometry.AddVerticalTube(
            new Vector3(worldX, 0.0f, worldZ),
            pillarBottom,
            pillarTop,
            PillarRadius,
            sideCount,
            color,
            supportSpecular);

        geometry.AddSupportConnector(anchor, topHeight, PillarRadius, color, supportSpecular);
    }
}
