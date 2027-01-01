using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal class AlpineCoaster : RideDefinition
{
    public AlpineCoaster() : base(RctRideType.AlpineCoaster)
    {
        SmoothMovement = true;
        TrackBankAngleDegrees = 25f;
        CenterlineHeightOffset = 0.4f;

        SupportStyle = RideSupportStyle.MetalFork;
        SupportTrackOffset = -0.2f;

        StationBuilder = new DefaultTrackStationBuilder { SupportStyle = RideSupportStyle.MetalBoxed };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return AlpineCoasterTrack.Build(track, lod);
    }
}
