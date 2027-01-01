using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class DinghySlide : RideDefinition
{
    public DinghySlide() : base(RctRideType.DinghySlide)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 1.35f;

        SupportStyle = RideSupportStyle.MetalTubes;
        SupportTrackOffset = -1.25f;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return DinghySlideTrack.Build(track, lod);
    }
}
