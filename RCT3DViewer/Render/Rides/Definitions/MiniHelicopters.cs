using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class MiniHelicopters : RideDefinition
{
    private const float RailRadius = 0.075f;
    private const float RailCenterY = 0.0f;



    public MiniHelicopters() : base(RctRideType.MiniHelicopters)
    {
        CenterlineHeightOffset = 0.5f;

        SupportTrackOffset = RailCenterY - 2f * RailRadius;
        SupportStyle = RideSupportStyle.MetalStick;

        StationBuilder = new DefaultTrackStationBuilder { SupportStyle = RideSupportStyle.MetalBoxed };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return MiniHelicoptersTrack.Build(track, lod);
    }
}
