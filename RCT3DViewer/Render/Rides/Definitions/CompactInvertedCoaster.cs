using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class CompactInvertedCoaster : RideDefinition
{
    public CompactInvertedCoaster() : base(RctRideType.CompactInvertedCoaster)
    {
        SmoothMovement = true;

        CenterlineHeightOffset = 3.0f;
        InvertedAnchorHeightOffset = -1.0f;
        //CenterlineVerticalOffset = -1.0f;

        SupportStyle = RideSupportStyle.MetalTubesInverted;
        SupportAttachment = new(WorldHeightOffset: 0.7f, ColumnLateralOffset: 1.4f, OffsetByTurn: true);

        StationBuilder = new DefaultTrackStationBuilder {
            PlatformHeight = 0.8f,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return CompactInvertedCoasterTrack.Build(track, lod);
    }
}
