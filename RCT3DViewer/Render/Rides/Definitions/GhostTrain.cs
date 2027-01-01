using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class GhostTrain : RideDefinition
{
    public GhostTrain() : base(RctRideType.GhostTrain)
    {
        CenterlineHeightOffset = 0.25f;

        SupportStyle = RideSupportStyle.MetalBoxed;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return GhostTrainTrack.Build(track, lod);
    }
}
