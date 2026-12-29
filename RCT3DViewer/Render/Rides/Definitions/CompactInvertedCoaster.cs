using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class CompactInvertedCoaster : RideDefinition
{
    private static readonly TrackRailSpecularData paintSpecular = new(100, 0);


    public CompactInvertedCoaster() : base(RctRideType.CompactInvertedCoaster)
    {
        SmoothMovement = true;

        CenterlineHeightOffset = 3.0f;
        InvertedAnchorHeightOffset = -1.0f;
        //CenterlineVerticalOffset = -1.0f;

        SupportStyle = RideSupportStyle.MetalTubesInverted;
        SupportAttachment = new(WorldHeightOffset: 0.7f, ColumnLateralOffset: 1.4f, OffsetByTurn: true);

        StationBuilder = new DefaultTrackStationBuilder {
            PlatformHeight = 0.8f,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        const float railHalfSeparation = 0.6f;
        const float railCenterY = 0f;
        const float railRadius = 0.075f;

        const float spineRadius = 0.175f;

        var part = new TrackPart {
            BraceInterval = 0.6f,
        };
        
        var railQuality = Math.Max(5 - lod, 3);
        var spineQuality = Math.Max(6 - lod, 4);

        // left
        part.AppendRailPart.Circle(-railHalfSeparation, railCenterY, railRadius, railQuality, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = paintSpecular;
        });

        // right
        part.AppendRailPart.Circle( railHalfSeparation, railCenterY, railRadius, railQuality, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = paintSpecular;
        });

        // center
        part.AppendRailPart.Circle(0f, railCenterY + 0.40f, spineRadius, spineQuality, shape => {
            shape.Swatch = TrackRailSwatch.Main;
            shape.Specular = paintSpecular;
        });

        if (lod < 2) {
            const float braceWidth = railHalfSeparation + 0.08f;

            var braceQuality = lod == 0 ? 4 : 3;

            // left
            part.AppendBracePart.Cylinder(
                new Vector3(-0.04f, railCenterY + 0.24f, 0f),
                new Vector3(-braceWidth, railCenterY + 0.16f, 0f),
                0.06f, braceQuality, shape => {
                    shape.Swatch = TrackRailSwatch.Main;
                    shape.Specular = paintSpecular;
                });

            part.AppendBracePart.Cylinder(
                new Vector3(-braceWidth, railCenterY + 0.16f, 0f),
                new Vector3(-braceWidth, railCenterY, 0f),
                0.06f, braceQuality, shape => {
                    shape.Swatch = TrackRailSwatch.Main;
                    shape.Specular = paintSpecular;
                });

            // right
            part.AppendBracePart.Cylinder(
                new Vector3( 0.04f, railCenterY + 0.24f, 0f),
                new Vector3( braceWidth, railCenterY + 0.16f, 0f),
                0.06f, braceQuality, shape => {
                    shape.Swatch = TrackRailSwatch.Main;
                    shape.Specular = paintSpecular;
                });

            part.AppendBracePart.Cylinder(
                new Vector3( braceWidth, railCenterY + 0.16f, 0f),
                new Vector3( braceWidth, railCenterY, 0f),
                0.06f, braceQuality, shape => {
                    shape.Swatch = TrackRailSwatch.Main;
                    shape.Specular = paintSpecular;
                });
        }

        return part;
    }
}
