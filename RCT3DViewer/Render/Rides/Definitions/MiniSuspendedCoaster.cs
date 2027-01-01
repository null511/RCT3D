using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class MiniSuspendedCoaster : RideDefinition
{
    public MiniSuspendedCoaster() : base(RctRideType.MiniSuspendedCoaster)
    {
        //SmoothMovement = true;
        CenterlineHeightOffset = 2.5f;

        SupportStyle = RideSupportStyle.MetalFork;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return JsonTrackDefinitions.MiniSuspended.Build(track, lod);
    }
}
