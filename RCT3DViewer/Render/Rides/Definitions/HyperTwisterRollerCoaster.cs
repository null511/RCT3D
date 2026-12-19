using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Definitions.Shared;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class HyperTwisterRollerCoaster : RideDefinition
{
    public HyperTwisterRollerCoaster() : base(RctRideType.HyperTwister)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.75f;

        SupportStyle = RideSupportStyle.MetalTubes;
        SupportTrackOffset = -0.5f;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return BoxSpineTrack.Build(track, lod);
    }
}
