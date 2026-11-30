using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Definitions.Shared;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class SubmarineRide : RideDefinition
{
    public SubmarineRide() : base(RCTRideType.SubmarineRide)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = -1.35f;

        StationBuilder = new DefaultTrackStationBuilder {
            HasBottomPlatform = false,
        };
    }

    protected override TrackPart GetTrackShape(RCTTrackElementData track)
    {
        return SteelWildMouseTrack.Build(track);
    }
}
