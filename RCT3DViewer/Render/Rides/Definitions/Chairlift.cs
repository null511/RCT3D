using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class Chairlift : RideDefinition
{
    public Chairlift() : base(RctRideType.Chairlift)
    {
        CenterlineHeightOffset = 2.6f;

        StationBuilder = new DefaultTrackStationBuilder {
            SupportStyle = RideSupportStyle.WoodenTruss,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod) =>
        TrackDefinitions.ChairliftTrack.Build(track, lod);
}
