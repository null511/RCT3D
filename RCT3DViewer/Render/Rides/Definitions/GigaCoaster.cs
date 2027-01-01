using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal class GigaCoaster : RideDefinition
{
    public GigaCoaster() : base(RctRideType.GigaCoaster)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.8f;

        SupportStyle = RideSupportStyle.MetalTubes;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return GigaCoasterTrack.Build(track, lod);
    }
}
