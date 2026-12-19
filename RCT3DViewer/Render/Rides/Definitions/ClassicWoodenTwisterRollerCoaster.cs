using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Definitions.Shared;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class ClassicWoodenTwisterRollerCoaster : RideDefinition
{
    public ClassicWoodenTwisterRollerCoaster() : base(RctRideType.ClassicWoodenTwisterRollerCoaster)
    {
        SmoothMovement = true;
        TrackBankAngleDegrees = 30f;
        CenterlineHeightOffset = WoodenCoasterTrack.CenterlineHeightOffset;

        SupportStyle = RideSupportStyle.WoodenTruss;
        //SupportTrackOffset = WoodenCoasterTrack.;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        return WoodenCoasterTrack.Build(track, lod);
    }
}
