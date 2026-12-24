using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class StandUpRollerCoaster : RideDefinition
{
    private const float RailRadius = 0.07f;
    private const float RailSeparation = 0.60f;

    private static readonly TrackRailSpecularData PaintSpecular = new(100, 0);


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
        var part = new TrackPart {
            BraceInterval = 0.8f,
        };

        var railQuality = Math.Max(5 - lod, 3);
        var spineQuality = Math.Max(6 - lod, 4);

        // left
        part.AppendRailPart.Circle(-RailSeparation, 0f, RailRadius, railQuality, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = PaintSpecular;
        });

        // right
        part.AppendRailPart.Circle( RailSeparation, 0f, RailRadius, railQuality, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = PaintSpecular;
        });

        // center
        part.AppendRailPart.Circle(0f, -0.22f, 0.18f, spineQuality, shape => {
            shape.Swatch = TrackRailSwatch.Main;
            shape.Specular = PaintSpecular;
        });

        if (lod < 2) {
            // TODO: braces

            if (track.HasChainLift != 0) {
                // lift
                part.AppendRailPart.Box(0f, -0.04f, 0.08f, 0.04f, shape => {
                    shape.Color = new TrackRgba8(30, 30, 30, 255);
                    shape.Specular = new TrackRailSpecularData(80, 255);
                });
            }
        }

        return part;
    }
}
