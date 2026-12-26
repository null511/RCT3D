using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class MineTrainCoaster : RideDefinition
{
    private const float RailHalfWidth = 0.03f;
    private const float RailHalfHeight = 0.05f;

    private static readonly TrackRgba8 railColor = new(149, 155, 158, 255);
    private static readonly TrackRailSpecularData railSpecular = new(90, 255);
    private static readonly TrackRailSpecularData woodSpecular = new(250, 0);


    public MineTrainCoaster() : base(RctRideType.MineTrainCoaster)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.5f;

        // TODO: supports

        StationBuilder = new DefaultTrackStationBuilder {
            PlatformHeight = 0.5f,
            SupportStyle = RideSupportStyle.MetalBoxed,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        const float railHalfSeparation = 0.30f;

        var part = new TrackPart {
            BraceInterval = 0.4f,
        };

        BuildRail(part, lod, -railHalfSeparation);
        BuildRail(part, lod,  railHalfSeparation);

        if (!track.Part.IsStationPlatform()) {
            if (lod < 2) {
                // ties
                const float braceHalfHeight = 0.025f;
                const float braceCenterY = -2f*RailHalfHeight - braceHalfHeight;

                part.AppendBracePart.Box(
                    new Vector3(0f, braceCenterY, 0f),
                    new Vector3(0.55f, braceHalfHeight, 0.07f),
                    shape => {
                        shape.Swatch = TrackRailSwatch.Main;
                        shape.Specular = woodSpecular;
                    });
            }
        }

        return part;
    }

    private static void BuildRail(TrackPart part, int lod, float centerX)
    {
        if (lod == 0) {
            const float edgeRadius = 0.01f;

            part.AppendRailPart.BoxRounded(centerX, -RailHalfHeight, RailHalfWidth, RailHalfHeight, edgeRadius, shape => {
                shape.Color = railColor;
                shape.Specular = railSpecular;
            });
        }
        else {
            part.AppendRailPart.Box(centerX, -RailHalfHeight, RailHalfWidth, RailHalfHeight, shape => {
                shape.Color = railColor;
                shape.Specular = railSpecular;
            });
        }
    }
}
