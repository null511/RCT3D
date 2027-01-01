using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class InvertedRollerCoaster : RideDefinition
{
    public InvertedRollerCoaster() : base(RctRideType.InvertedRollerCoaster)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 2.8f;
        CenterlineVerticalOffset = -1.0f;
        InvertedAnchorHeightOffset = -1.0f;

        SupportStyle = RideSupportStyle.MetalBoxed;
        SupportAttachment = new(ProfileOffset: new(0f, 0.75f), ColumnLateralOffset: 1.4f, OffsetByTurn: true);

        StationBuilder = new DefaultTrackStationBuilder {
            PlatformHeight = 0.75f,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return JsonTrackDefinitions.InvertedRollerCoaster.Build(track, lod);
    }
}
