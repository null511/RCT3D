using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal class WaterCoaster : RideDefinition
{
    public WaterCoaster() : base(RctRideType.WaterCoaster)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.25f;

        SupportStyle = RideSupportStyle.MetalFork;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod) =>
        WaterCoasterTrack.Build(track, lod);
}
