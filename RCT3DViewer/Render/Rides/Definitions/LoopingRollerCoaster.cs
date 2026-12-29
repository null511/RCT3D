using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Definitions.Shared;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal class LoopingRollerCoaster : RideDefinition
{
    public LoopingRollerCoaster() : base(RctRideType.LoopingRollerCoaster)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = SchwarzkopfTrack.CenterlineHeightOffset;
        InvertedAnchorHeightOffset = -1.5f;
        CenterlineVerticalOffset = -1.0f;

        SupportStyle = RideSupportStyle.MetalTubes;
        SupportTrackOffset = -0.07f;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return SchwarzkopfTrack.Build(track, lod);
    }
}
