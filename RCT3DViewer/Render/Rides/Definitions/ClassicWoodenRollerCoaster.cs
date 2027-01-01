using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class ClassicWoodenRollerCoaster : RideDefinition
{
    public ClassicWoodenRollerCoaster() : base(RctRideType.ClassicWoodenRollerCoaster)
    {
        SmoothMovement = true;
        TrackBankAngleDegrees = 30f;

        CenterlineHeightOffset = WoodenCoasterTrack.CenterlineHeightOffset;
        InvertedAnchorHeightOffset = -1.0f;
        //CenterlineVerticalOffset = -1.0f;

        SupportStyle = RideSupportStyle.WoodenTruss;

        StationBuilder = new DefaultTrackStationBuilder {
            PlatformHeight = 1.0f,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return JsonTrackDefinitions.SelectWooden(track).Build(track, lod);
    }
}
