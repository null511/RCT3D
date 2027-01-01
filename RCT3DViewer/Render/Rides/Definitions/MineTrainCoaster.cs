using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class MineTrainCoaster : RideDefinition
{
    public MineTrainCoaster() : base(RctRideType.MineTrainCoaster)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.5f;

        // TODO: supports

        StationBuilder = new DefaultTrackStationBuilder {
            PlatformHeight = 0.5f,
            SupportStyle = RideSupportStyle.MetalBoxed,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return JsonTrackDefinitions.MineTrain.Build(track, lod);
    }
}
