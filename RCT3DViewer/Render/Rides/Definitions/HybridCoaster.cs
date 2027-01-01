using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal class HybridCoaster : RideDefinition
{
    public HybridCoaster() : base(RctRideType.HybridCoaster)
    {
        CenterlineHeightOffset = 1f;

        SupportStyle = RideSupportStyle.WoodenTruss;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return JsonTrackDefinitions.Hybrid.Build(track, lod);
    }
}
