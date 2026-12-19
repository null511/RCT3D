using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Render.Rides.Definitions;

internal class VirginiaReel : RideDefinition
{
    private static readonly TrackRailSpecularData PlatformSpecular = new(160, 0);
    private static readonly TrackRailSpecularData RailSpecular = new(90, 240);


    public VirginiaReel() : base(RctRideType.VirginiaReel)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.5f;

        SupportStyle = RideSupportStyle.WoodenTruss;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        const float baseHalfWidth = 0.90f;
        const float baseHalfHeight = 0.16f;

        const float railHalfWidth = 0.015f;
        const float railHalfHeight = 0.06f;

        const float railCenterY = 0.12f;

        var part = new TrackPart {
            BraceInterval = 0.5f,
        };

        part.AppendRailPart.Box(0f, -baseHalfHeight, baseHalfWidth, baseHalfHeight, shape => {
            shape.Swatch = TrackRailSwatch.Main;
            shape.Specular = PlatformSpecular;
        });

        const float railCenterX = baseHalfWidth - railHalfWidth;

        // left rail
        part.AppendRailPart.Box(-railCenterX, railCenterY, railHalfWidth, railHalfHeight, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = RailSpecular;
        });

        // right rail
        part.AppendRailPart.Box( railCenterX, railCenterY, railHalfWidth, railHalfHeight, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = RailSpecular;
        });

        const float braceSize = 0.06f;

        const float braceCenterX = baseHalfWidth + braceSize;

        var braceBottom = -2f * baseHalfHeight;
        var braceTop = railCenterY + railHalfHeight;
        var braceCenterY = (braceBottom + braceTop) * 0.5f;
        var braceHalfHeight = (braceTop - braceBottom) * 0.5f;

        // left brace
        part.AppendBracePart.Box(
            new Vector3(-braceCenterX, braceCenterY, 0f),
            new Vector3(braceSize, braceHalfHeight, braceSize),
            shape => {
                shape.Swatch = TrackRailSwatch.Main;
                shape.Specular = PlatformSpecular;
            });

        // right brace
        part.AppendBracePart.Box(
            new Vector3( braceCenterX, braceCenterY, 0f),
            new Vector3(braceSize, braceHalfHeight, braceSize),
            shape => {
                shape.Swatch = TrackRailSwatch.Main;
                shape.Specular = PlatformSpecular;
            });

        return part;
    }
}
