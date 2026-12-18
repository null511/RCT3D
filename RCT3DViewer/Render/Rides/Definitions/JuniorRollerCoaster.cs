using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Definitions.Shared;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class JuniorRollerCoaster : RideDefinition
{
    public JuniorRollerCoaster() : base(RctRideType.JuniorRollerCoaster)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.5f;
        //Vehicles.LocalOffset = 0.25f;

        SupportStyle = RideSupportStyle.MetalFork;

        StationBuilder = new DefaultTrackStationBuilder { SupportStyle = RideSupportStyle.MetalBoxed };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track)
    {
        return MiniSteelTrack.Build(track);
    }
}
