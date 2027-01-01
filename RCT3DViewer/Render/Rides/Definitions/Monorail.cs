using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Render.Rides.Definitions;

internal class Monorail : RideDefinition
{
    public Monorail() : base(RctRideType.Monorail)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.8f;

        SupportStyle = RideSupportStyle.MetalBoxed;
        SupportTrackOffset = -0.3f;

        StationBuilder = new DefaultTrackStationBuilder {
            PlatformHeight = 0.75f,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return MonorailTrack.Build(track, lod);
    }
}
