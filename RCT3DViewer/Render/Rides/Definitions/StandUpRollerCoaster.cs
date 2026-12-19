using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Definitions.Shared;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class StandUpRollerCoaster : RideDefinition
{
    public StandUpRollerCoaster() : base(RctRideType.StandUpRollerCoaster)
    {
        TrackBankAngleDegrees = 30f;

        SupportStyle = RideSupportStyle.MetalTubes;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return SchwarzkopfTrack.Build(track, lod);
    }
}
