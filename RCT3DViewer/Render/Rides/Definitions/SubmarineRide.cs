using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Definitions.Shared;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class SubmarineRide : RideDefinition
{
    public SubmarineRide() : base(RctRideType.SubmarineRide)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = -1.35f;

        StationBuilder = new DefaultTrackStationBuilder {
            HasBase = false,
            PlatformHeight = 0.1f,
            SupportStyle = RideSupportStyle.None,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return SteelWildMouseTrack.Build(track, lod);
    }
}
