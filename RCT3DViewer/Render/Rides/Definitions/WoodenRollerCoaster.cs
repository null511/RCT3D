using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Definitions.Shared;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class WoodenRollerCoaster : RideDefinition
{
    public WoodenRollerCoaster() : base(RctRideType.WoodenRollerCoaster)
    {
        SmoothMovement = true;

        CenterlineHeightOffset = WoodenCoasterTrack.CenterlineHeightOffset;
        InvertedAnchorHeightOffset = -2.0f;
        CenterlineVerticalOffset = -0.5f;

        SupportStyle = RideSupportStyle.WoodenTruss;

        StationBuilder = new DefaultTrackStationBuilder {
            PlatformHeight = 1.0f,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return WoodenCoasterTrack.Build(track, lod);
    }
}
