using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Terrain;
using System.Numerics;

namespace RCT3D.Render.Rides.Supports.Builders;

internal sealed class MetalStickSupportMeshBuilder : IRideSupportMeshBuilder
{
    private const float ColumnHalfWidth = 0.05f;

    private static readonly TrackRailSpecularData supportSpecular = new(150, 190);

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
            ?? TileSurfaceHeight.GetHeight(surface, anchor.SurfaceTileX, anchor.SurfaceTileY, worldX, worldZ);

        var topHeight = anchor.Position.Y
            + placement.HeightExtra * WorldUnits.HeightPerBaseUnit / 8.0f
            + trackHeightOffset;

        if (topHeight <= groundHeight) return;

        var center = new Vector3(worldX, (groundHeight + topHeight) * 0.5f, worldZ);
        geometry.AddVerticalTube(center, groundHeight, topHeight, ColumnHalfWidth, 5, color, supportSpecular);
        geometry.AddSupportConnector(anchor, topHeight, ColumnHalfWidth, color, supportSpecular);
    }
}
