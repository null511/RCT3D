using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class GoKarts : RideDefinition
{
    public GoKarts() : base(RctRideType.GoKarts)
    {
        CenterlineHeightOffset = 0.1f;

        SupportStyle = RideSupportStyle.WoodenTruss;
        StationBuilder = new DefaultTrackStationBuilder { RenderPlatform = false };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return GoKartsTrack.Build(track, lod);
    }
}
