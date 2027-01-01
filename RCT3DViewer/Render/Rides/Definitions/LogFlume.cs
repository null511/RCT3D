using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class LogFlume : RideDefinition
{
    public LogFlume() : base(RctRideType.LogFlume)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.5f;

        SupportStyle = RideSupportStyle.MetalBoxed;
        SupportTrackOffset = -0.21f;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod) =>
        JsonTrackDefinitions.LogFlume.Build(track, lod);
}
