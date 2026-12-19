using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Definitions.Shared;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class MonsterTrucks : RideDefinition
{
    public MonsterTrucks() : base(RctRideType.MonsterTrucks)
    {
        SupportStyle = RideSupportStyle.MetalBoxed;

        CenterlineHeightOffset = 0.12f;
        SupportTrackOffset = -0.08f;
        //Vehicles.LocalOffset = 0.2f;
        StationBuilder = new DefaultTrackStationBuilder { RenderPlatform = false };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return CarRideTrack.Build(track);
    }
}
