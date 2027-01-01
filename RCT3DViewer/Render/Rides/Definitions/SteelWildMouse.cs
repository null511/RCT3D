using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class SteelWildMouse : RideDefinition
{
    public SteelWildMouse() : base(RctRideType.SteelWildMouse)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = SteelWildMouseTrack.CenterlineHeight;

        SupportStyle = RideSupportStyle.MetalTubes;

        StationBuilder = new DefaultTrackStationBuilder { SupportStyle = RideSupportStyle.MetalBoxed };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return JsonTrackDefinitions.SteelWildMouse.Build(track, lod);
    }
}
