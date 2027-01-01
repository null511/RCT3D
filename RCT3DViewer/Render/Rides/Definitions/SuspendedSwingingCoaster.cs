using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class SuspendedSwingingCoaster : RideDefinition
{
    public SuspendedSwingingCoaster() : base(RctRideType.SuspendedSwingingCoaster)
    {
        CenterlineHeightOffset = 3.0f;

        SupportStyle = RideSupportStyle.MetalTubes;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return JsonTrackDefinitions.SuspendedSwinging.Build(track, lod);
    }
}
