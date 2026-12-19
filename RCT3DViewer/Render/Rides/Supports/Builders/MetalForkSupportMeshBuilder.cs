using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Terrain;
using System.Numerics;

namespace RCT3D.Render.Rides.Supports.Builders;

internal sealed class MetalForkSupportMeshBuilder : IRideSupportMeshBuilder
{
    private const float BeamHalfWidth = 0.06f;
    private const float CouplingHalfWidth = 0.08f;
    private const float CouplingHalfDepth = 0.08f;
    private const float ForkHalfSpan = 0.4f;
    private const float ForkBaseRise = 0.4f;
    private const float SupportSurfaceOffset = -0.08f;
    private const float CouplingSpacing = 4.0f;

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
        var trackDirection = new Vector3(anchor.Tangent.X, 0.0f, anchor.Tangent.Z);

        trackDirection = trackDirection.LengthSquared() <= float.Epsilon
            ? TrackCenterlineGeometry.GetTrackDirection(track.Direction)
            : Vector3.Normalize(trackDirection);

        var lateralDirection = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, trackDirection));
        var center = new Vector3(anchor.ColumnPosition.X, 0f, anchor.ColumnPosition.Z);

        var groundHeight = anchor.SupportBaseHeight
            ?? TileSurfaceHeight.GetHeight(surface, anchor.SurfaceTileX, anchor.SurfaceTileY, center.X, center.Z) + SupportSurfaceOffset;

        var topHeight = anchor.Position.Y
            + placement.HeightExtra * WorldUnits.HeightPerBaseUnit / 8.0f
            + trackHeightOffset;

        if (topHeight <= groundHeight + ForkBaseRise) return;

        center.Y = groundHeight;
        var beamEnd = new Vector3(center.X, topHeight, center.Z);
        geometry.AddBeam(center, beamEnd, lateralDirection, BeamHalfWidth, BeamHalfWidth, color, supportSpecular);
        geometry.AddSupportConnector(anchor, topHeight, BeamHalfWidth, color, supportSpecular);

        if (lod < 2) {
            var forkTop = center + Vector3.UnitY * ForkBaseRise;
            var leftFoot = center - lateralDirection * ForkHalfSpan;
            var rightFoot = center + lateralDirection * ForkHalfSpan;
            geometry.AddBeam(leftFoot, forkTop, trackDirection, BeamHalfWidth, BeamHalfWidth, color, supportSpecular);
            geometry.AddBeam(rightFoot, forkTop, trackDirection, BeamHalfWidth, BeamHalfWidth, color, supportSpecular);

            var supportHeight = center.Y;
            while (supportHeight + CouplingSpacing < topHeight) {
                supportHeight += CouplingSpacing;
                var couplingCenter = new Vector3(center.X, supportHeight, center.Z);
                geometry.AddBox(couplingCenter, new Vector3(CouplingHalfWidth, BeamHalfWidth, CouplingHalfDepth), color, supportSpecular);
            }
        }
    }
}
