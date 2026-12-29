using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Definitions.Shared;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal class VerticalDropRollerCoaster : RideDefinition
{
    public VerticalDropRollerCoaster() : base(RctRideType.VerticalDropRollerCoaster)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.75f;
        InvertedAnchorHeightOffset = -1.0f;
        CenterlineVerticalOffset = -1.0f;

        SupportStyle = RideSupportStyle.MetalBoxed;
        SupportTrackOffset = -0.5f;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return BoxSpineTrack.Build(track, lod);
    }
}
