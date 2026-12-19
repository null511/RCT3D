using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class Chairlift : RideDefinition
{
    private static readonly TrackRgba8 RailColor = new(230, 230, 230, 255);
    private static readonly TrackRailSpecularData RailSpecular = new(80, 255);


    public Chairlift() : base(RctRideType.Chairlift)
    {
        //SmoothMovement = true;
        CenterlineHeightOffset = 2.6f;

        StationBuilder = new DefaultTrackStationBuilder {
            SupportStyle = RideSupportStyle.WoodenTruss,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        const float railHalfSeparation = 0.93f;
        const float railCenterY = 0f;
        const float railRadius = 0.02f;

        var part = new TrackPart();

        //if (track.Part != RctTrackElementType.EndStation) {
            var quality = Math.Max(5 - lod, 3);

            part.AppendRailPart.Circle(-railHalfSeparation, railCenterY, railRadius, quality, shape => {
                shape.Color = RailColor;
                shape.Specular = RailSpecular;
            });

            part.AppendRailPart.Circle( railHalfSeparation, railCenterY, railRadius, quality, shape => {
                shape.Color = RailColor;
                shape.Specular = RailSpecular;
            });
        //}

        return part;
    }
}
