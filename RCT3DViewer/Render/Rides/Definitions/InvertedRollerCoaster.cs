using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class InvertedRollerCoaster : RideDefinition
{
    private static readonly TrackRailSpecularData railSpecular = new(100, 0);


    public InvertedRollerCoaster() : base(RctRideType.InvertedRollerCoaster)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 2.0f;

        SupportStyle = RideSupportStyle.MetalBoxed;
        SupportAttachment = new(ProfileOffset: new(0f, 1.60f), ColumnLateralOffset: 1.4f, OffsetByTurn: true);

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        const float railSeparation = 0.53f;
        const float railRadius = 0.07f;
        const float railCenterY = 0.90f;

        var part = new TrackPart();

        // left
        part.AppendRailPart.Circle(-railSeparation, railCenterY, railRadius, 5, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = railSpecular;
        });

        // right
        part.AppendRailPart.Circle( railSeparation, railCenterY, railRadius, 5, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = railSpecular;
        });

        // center
        part.AppendRailPart.Box(0f, 1.35f, 0.30f, 0.25f, p => {
            p.Swatch = TrackRailSwatch.Alternate;
            p.Specular = railSpecular;
        });

        return part;
    }
}
