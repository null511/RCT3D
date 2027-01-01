using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class MineRide : RideDefinition
{
    public MineRide() : base(RctRideType.MineRide)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.5f;

        SupportStyle = RideSupportStyle.MetalFork;

        StationBuilder = new DefaultTrackStationBuilder {
            PlatformHeight = 0.5f,
            SupportStyle = RideSupportStyle.MetalTubes,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return JsonTrackDefinitions.MineRide.Build(track, lod);
    }
}
