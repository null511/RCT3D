using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Render.Rides.Definitions;

internal class MiniatureRailway : RideDefinition
{
    private const float RailHalfHeight = 0.06f;
    private const float RailHalfWidth = 0.04f;

    private const float TieHalfHeight = 0.16f;

    private static readonly TrackRgba8 BallastColor = new(153, 152, 113, 255);
    private static readonly TrackRailSpecularData BallastSpecular = new(220, 0);

    private static readonly TrackRgba8 WoodColor = new(91, 52, 29, 255);
    private static readonly TrackRailSpecularData WoodSpecular = new(180, 0);

    private static readonly TrackRgba8 RailColor = new(187, 200, 209, 255);
    private static readonly TrackRailSpecularData RailSpecular = new(80, 255);


    public MiniatureRailway() : base(RctRideType.MiniatureRailway)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.36f;

        SupportStyle = RideSupportStyle.WoodenTruss;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        const float railHalfSeparation = 0.4f;

        var part = new TrackPart {
            BraceInterval = 0.5f,
        };

        BuildRail(part, lod, -railHalfSeparation);
        BuildRail(part, lod,  railHalfSeparation);

        if (!track.Part.IsStationPlatform()) {
            // ballast
            part.RailProfiles.Add(new TrackRailProfileShape([
                new Vector2( 1.2f, -0.39f),
                new Vector2( 0.5f, -0.19f),

                new Vector2( 0.0f, -0.17f),

                new Vector2(-0.5f, -0.19f),
                new Vector2(-1.2f, -0.39f),
            ], false) {
                Color = BallastColor,
                Specular = BallastSpecular,
            });

            if (lod < 2) {
                const float tieCenterY = -2f * RailHalfHeight - TieHalfHeight;

                // ties
                part.AppendBracePart.Box(
                    new Vector3(0f, tieCenterY, 0f),
                    new Vector3(0.64f, TieHalfHeight, 0.08f),
                    p => {
                        p.Color = WoodColor;
                        p.Specular = WoodSpecular;
                    });
            }
        }

        return part;
    }

    private static void BuildRail(TrackPart part, int lod, float centerX)
    {
        if (lod == 0) {
            const float edgeRadius = 0.014f;

            part.AppendRailPart.BoxRounded(centerX, -RailHalfHeight, RailHalfWidth, RailHalfHeight, edgeRadius, shape => {
                shape.Color = RailColor;
                shape.Specular = RailSpecular;
            });
        }
        else {
            part.AppendRailPart.Box(centerX, -RailHalfHeight, RailHalfWidth, RailHalfHeight, shape => {
                shape.Color = RailColor;
                shape.Specular = RailSpecular;
            });
        }
    }
}
