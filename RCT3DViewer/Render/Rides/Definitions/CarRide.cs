using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Definitions.Shared;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class CarRide : RideDefinition
{
    public CarRide() : base(RctRideType.CarRide)
    {
        CenterlineHeightOffset = 0.12f;
        SupportTrackOffset = -0.08f;

        SupportStyle = RideSupportStyle.MetalBoxed;

        StationBuilder = new DefaultTrackStationBuilder {
            RenderPlatform = false,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return CarRideTrack.Build(track, lod);
    }
}
