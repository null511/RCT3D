using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class SingleRailRollerCoaster : RideDefinition
{
    public SingleRailRollerCoaster() : base(RctRideType.SingleRailRollerCoaster)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.3f;

        SupportStyle = RideSupportStyle.MetalTubes;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return JsonTrackDefinitions.SingleRail.Build(track, lod);
    }
}
