using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class StandUpRollerCoaster : RideDefinition
{
    public StandUpRollerCoaster() : base(RctRideType.StandUpRollerCoaster)
    {
        TrackBankAngleDegrees = 30f;
        CenterlineHeightOffset = 0.7f;
        SmoothMovement = true;

        SupportStyle = RideSupportStyle.MetalTubes;

        StationBuilder = new DefaultTrackStationBuilder {
            PlatformHeight = 0.5f,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return JsonTrackDefinitions.StandUp.Build(track, lod);
    }
}
