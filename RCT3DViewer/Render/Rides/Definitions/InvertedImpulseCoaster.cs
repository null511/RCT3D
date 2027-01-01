using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class InvertedImpulseCoaster : RideDefinition
{
    public InvertedImpulseCoaster() : base(RctRideType.InvertedImpulseCoaster)
    {
        CenterlineHeightOffset = 3.0f;
        //Vehicles.LocalOffset = -0.5f;

        SupportStyle = RideSupportStyle.MetalTubesInverted;
        SupportAttachment = new(WorldHeightOffset: 1.38f, ColumnLateralOffset: 1.4f, OffsetByTurn: true);

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return InvertedImpulseCoasterTrack.Build(track, lod);
    }
}
