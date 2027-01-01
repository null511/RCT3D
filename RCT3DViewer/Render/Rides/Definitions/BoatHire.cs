using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class BoatHire : RideDefinition
{
    public BoatHire() : base(RctRideType.BoatHire)
    {
        SmoothMovement = true;

        StationBuilder = new DefaultTrackStationBuilder {
            HasBase = false,
            PlatformHeight = 0.25f,
            SupportStyle = RideSupportStyle.None,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return JsonTrackDefinitions.BoatHire.Build(track, lod);
    }
}
