using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class Steeplechase : RideDefinition
{
    public Steeplechase() : base(RctRideType.Steeplechase)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.3f;

        SupportStyle = RideSupportStyle.MetalStick;
        SupportTrackOffset = -0.2f;

        StationBuilder = new DefaultTrackStationBuilder {
            SupportStyle = RideSupportStyle.MetalBoxed,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return JsonTrackDefinitions.Steeplechase.Build(track, lod);
    }
}
