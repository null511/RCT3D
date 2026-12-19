using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Terrain;
using System.Numerics;

namespace RCT3D.Render.Rides.Supports.Builders;

internal sealed class MetalBoxedSupportMeshBuilder : IRideSupportMeshBuilder
{
    private const float FootingHalfWidth = 0.30f;
    private const float FootingHalfHeight = 0.24f;

    private const float ColumnHalfWidth = 0.18f;
    private const float ColumnTopThickness = 0.08f;

    private const float SupportSurfaceOffset = -0.2f;

    private static readonly TrackRailSpecularData supportSpecular = new(150, 190);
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

        if (topHeight <= groundHeight + FootingHalfHeight * 2.0f) return;

        AddSupportColumn(geometry, new Vector3(worldX, groundHeight, worldZ), topHeight, color, lod);
        geometry.AddSupportConnector(anchor, topHeight, ColumnHalfWidth, color, supportSpecular);
    }

    private static void AddSupportColumn(
        RideSupportMeshGeometry geometry,
        Vector3 basePosition,
        float topHeight,
        TrackRgba8 color,
        int lod)
    {
        if (lod < 2) {
            var footingCenter = basePosition + Vector3.UnitY * FootingHalfHeight;

            geometry.AddBox(footingCenter, new Vector3(FootingHalfWidth, FootingHalfHeight, FootingHalfWidth), footingColor, supportSpecular);
        }

        var columnBottom = basePosition.Y + FootingHalfHeight * 2.0f;
        var columnTop = topHeight - ColumnTopThickness;

        if (columnTop > columnBottom) {
            var columnCenter = new Vector3(basePosition.X, (columnBottom + columnTop) * 0.5f, basePosition.Z);
            var columnHalfHeight = (columnTop - columnBottom) * 0.5f;

            geometry.AddBox(columnCenter, new Vector3(ColumnHalfWidth, columnHalfHeight, ColumnHalfWidth), color, supportSpecular);
        }
    }
}
