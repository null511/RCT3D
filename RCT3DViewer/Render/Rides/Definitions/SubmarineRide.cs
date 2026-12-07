using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Definitions.Shared;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class SubmarineRide : RideDefinition
{
    public SubmarineRide() : base(RctRideType.SubmarineRide)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = -1.35f;

        StationBuilder = new DefaultTrackStationBuilder {
            HasBottomPlatform = false,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track)
    {
        return SteelWildMouseTrack.Build(track);
    }
}
