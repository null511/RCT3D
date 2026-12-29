using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Render.Rides.Definitions;

internal class MultiDimensionRollerCoaster : RideDefinition
{
    private static readonly TrackRailSpecularData railSpecular = new(100, 20);


    public MultiDimensionRollerCoaster() : base(RctRideType.MultiDimensionRollerCoaster)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.5f;

        // TODO: verify support style
        SupportStyle = RideSupportStyle.MetalTubes;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        const float innerRailRadius = 0.07f;
        const float outerRailRadius = 0.05f;
        const float innerRailHalfSeparation = 0.5f;
        const float outerRailHalfSeparation = 0.7f;

        var part = new TrackPart {
            BraceInterval = 0.6f,
        };

        var innerRailCenterY = 0.1f;
        var outerRailCenterY = -0.1f;

        // inner left rail
        part.AppendRailPart.Circle(-innerRailHalfSeparation, innerRailCenterY, innerRailRadius, 5, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = railSpecular;
        });

        // inner right rail
        part.AppendRailPart.Circle( innerRailHalfSeparation, innerRailCenterY, innerRailRadius, 5, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = railSpecular;
        });

        // outer left rail
        part.AppendRailPart.Circle(-outerRailHalfSeparation, outerRailCenterY, outerRailRadius, 5, shape => {
            shape.Swatch = TrackRailSwatch.Main;
            shape.Specular = railSpecular;
        });

        // outer right rail
        part.AppendRailPart.Circle( outerRailHalfSeparation, outerRailCenterY, outerRailRadius, 5, shape => {
            shape.Swatch = TrackRailSwatch.Main;
            shape.Specular = railSpecular;
        });

        // main beam
        part.AppendRailPart.Circle(0f, -0.4f, 0.14f, 6, shape => {
            shape.Swatch = TrackRailSwatch.Main;
            shape.Specular = railSpecular;
        });

        const float braceCenterY = -0.4f;
        const float braceHalfSize = 0.04f;

        var braceSideCenterX = (outerRailHalfSeparation + innerRailHalfSeparation) * 0.5f;
        var braceSideCenterY = 0f;
        var braceSideHalfHeight = 0.2f;

        var braceHalfWidth = outerRailHalfSeparation - outerRailRadius;

        // brace base
        part.AppendBracePart.Box(
            new Vector3(0f, braceCenterY, 0f),
            new Vector3(braceHalfWidth, braceHalfSize, braceHalfSize),
            shape => {
                shape.Swatch = TrackRailSwatch.Main;
                shape.Specular = railSpecular;
            });

        // brace left
        part.AppendBracePart.Box(
            new Vector3(-braceSideCenterX, braceSideCenterY, 0f),
            new Vector3(braceHalfSize, braceSideHalfHeight, braceHalfSize),
            shape => {
                shape.Swatch = TrackRailSwatch.Main;
                shape.Specular = railSpecular;
            });

        // brace right
        part.AppendBracePart.Box(
            new Vector3( braceSideCenterX, braceSideCenterY, 0f),
            new Vector3(braceHalfSize, braceSideHalfHeight, braceHalfSize),
            shape => {
                shape.Swatch = TrackRailSwatch.Main;
                shape.Specular = railSpecular;
            });

        return part;
    }
}
