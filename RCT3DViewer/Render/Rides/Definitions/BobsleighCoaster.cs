using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class BobsleighCoaster : RideDefinition
{
    public BobsleighCoaster() : base(RctRideType.BobsleighCoaster)
    {
        //SmoothMovement = true;
        CenterlineHeightOffset = 0.65f;

        SupportStyle = RideSupportStyle.MetalTubes;
        SupportTrackOffset = -0.45f;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return JsonTrackDefinitions.SelectBobsleigh(track).Build(track, lod);
    }
}
