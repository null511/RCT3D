using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class AirPoweredVerticalCoaster : RideDefinition
{
    public AirPoweredVerticalCoaster() : base(RctRideType.AirPoweredVerticalCoaster)
    {
        CenterlineHeightOffset = 0.25f;
        CenterlineVerticalOffset = -1.2f;

        SupportStyle = RideSupportStyle.WoodenTruss;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return JsonTrackDefinitions.AirPoweredVertical.Build(track, lod);
    }
}
