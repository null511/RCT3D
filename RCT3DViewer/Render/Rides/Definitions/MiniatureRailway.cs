using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Render.Rides.Definitions;

internal class MiniatureRailway : RideDefinition
{
    private const float RailHeight = 0.11f;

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

    protected override TrackPart GetTrackShape(RctTrackElementData track)
    {
        const float railHalfSeparation = 0.4f;

        var shape = new TrackPart {
            BraceInterval = 0.5f,
            RailProfiles = [
                CreateRailRectangle(-railHalfSeparation),
                CreateRailRectangle( railHalfSeparation),
            ],
        };

        if (!track.Part.IsStationPlatform()) {
            // ballast
            shape.RailProfiles.Add(new TrackRailProfileShape([
                new Vector2( 1.2f, -0.39f),
                new Vector2( 0.5f, -0.19f),

                new Vector2( 0.0f, -0.17f),

                new Vector2(-0.5f, -0.19f),
                new Vector2(-1.2f, -0.39f),
            ], false) {
                Color = BallastColor,
                Specular = BallastSpecular,
            });

            const float TieHalfHeight = 0.16f;

            var tieCenterY = -RailHeight - TieHalfHeight;

            // ties
            shape.AppendBracePart.Box(
                new Vector3(0f, tieCenterY, 0f),
                new Vector3(0.64f, TieHalfHeight, 0.08f),
                p => {
                    p.Color = WoodColor;
                    p.Specular = WoodSpecular;
                });
        }

        return shape;
    }

    private static TrackRailProfileShape CreateRailRectangle(float centerX)
    {
        const float halfWidth = 0.042f;
        const float radius = 0.014f;

        return new TrackRailProfileShape([
            new Vector2(centerX + halfWidth, -RailHeight),

            new Vector2(centerX + halfWidth, -2f*radius),
            new Vector2(centerX + halfWidth, -radius),
            new Vector2(centerX + halfWidth-radius, 0f),
            new Vector2(centerX + halfWidth-2f*radius, 0f),

            new Vector2(centerX - halfWidth+2f*radius, 0f),
            new Vector2(centerX - halfWidth+radius, 0f),
            new Vector2(centerX - halfWidth, -radius),
            new Vector2(centerX - halfWidth, -2f*radius),

            new Vector2(centerX - halfWidth, -RailHeight),
        ], false) {
            Color = RailColor,
            Specular = RailSpecular,
        };
    }
}
