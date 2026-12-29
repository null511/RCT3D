using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class InvertedRollerCoaster : RideDefinition
{
    private static readonly TrackRailSpecularData paintSpecular = new(100, 0);

    private static readonly TrackRgba8 chainColor = new(60, 60, 60, 255);
    private static readonly TrackRailSpecularData chainSpecular = new(80, 255);


    public InvertedRollerCoaster() : base(RctRideType.InvertedRollerCoaster)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 2.8f;
        CenterlineVerticalOffset = -1.0f;
        InvertedAnchorHeightOffset = -1.0f;

        SupportStyle = RideSupportStyle.MetalBoxed;
        SupportAttachment = new(ProfileOffset: new(0f, 0.75f), ColumnLateralOffset: 1.4f, OffsetByTurn: true);

        StationBuilder = new DefaultTrackStationBuilder {
            PlatformHeight = 0.75f,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        var part = new TrackPart {
            BraceInterval = 0.6f,
        };

        const float railSeparation = 0.53f;
        const float railRadius = 0.07f;

        var railQuality = Math.Max(5 - lod, 3);

        // left
        part.AppendRailPart.Circle(-railSeparation, 0f, railRadius, railQuality, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = paintSpecular;
        });

        // right
        part.AppendRailPart.Circle( railSeparation, 0f, railRadius, railQuality, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = paintSpecular;
        });

        const float spineHalfWidth = 0.24f;
        const float spineHalfHeight = 0.21f;
        const float spineCenterY = 0.50f;

        // center
        if (lod == 0) {
            part.AppendRailPart.BoxRounded(0f, spineCenterY, spineHalfWidth, spineHalfHeight, 0.04f, p => {
                p.Swatch = TrackRailSwatch.Alternate;
                p.Specular = paintSpecular;
            });
        }
        else {
            part.AppendRailPart.Box(0f, spineCenterY, spineHalfWidth, spineHalfHeight, p => {
                p.Swatch = TrackRailSwatch.Alternate;
                p.Specular = paintSpecular;
            });
        }

        if (lod < 2) {
            // TODO: braces

            if (track.HasChainLift != 0) {
                // lift
                part.AppendRailPart.Box(0f, 0.1f, 0.2f, 0.1f, shape => {
                    shape.Color = chainColor;
                    shape.Specular = chainSpecular;
                });
            }
        }

        return part;
    }
}
