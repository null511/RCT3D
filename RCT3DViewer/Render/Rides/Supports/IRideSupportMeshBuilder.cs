using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;

namespace RCT3D.Render.Rides.Supports;

internal interface IRideSupportMeshBuilder
{
    TrackSupportPlacementMode PlacementMode { get; }

    bool HasDefaultSupportPlacements => false;

    void GetDefaultSupportPlacements(RctTrackElementData track, List<TrackSupportPlacement> placements) => placements.Clear();

    void AddSupport(RctTrackElementData track,
        TrackSupportPlacement placement,
        TrackSupportAnchor anchor,
        RideSupportMeshGeometry geometry,
        RctTileSurfaceData surface,
        TrackRgba8 color,
        float trackHeightOffset, int lod);
}
