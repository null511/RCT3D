using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal class HeartlineTwisterCoaster : RideDefinition
{
    public HeartlineTwisterCoaster() : base(RctRideType.HeartlineTwisterCoaster)
    {
        CenterlineHeightOffset = 1.0f;

        // TODO: support type = mine ride

        StationBuilder = new DefaultTrackStationBuilder { SupportStyle = RideSupportStyle.MetalTubes };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return JsonTrackDefinitions.Heartline.Build(track, lod);
    }
}
