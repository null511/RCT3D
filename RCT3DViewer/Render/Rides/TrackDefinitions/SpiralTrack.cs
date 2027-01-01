using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;
using System.Numerics;

namespace RCT3D.Render.Rides.TrackDefinitions;

internal static class SpiralTrack
{
    private static readonly TrackRailSpecularData railSpecular = new(80, 20);


    public static TrackPart BuildStructure(RctTrackElementData track, int lod)
    {
        const float railSeparation = 0.42f;
        const float railCenterY = 0f;

        var part = new TrackPart {
            BraceInterval = 0.8f,
        };

        part.AppendBracePart.Cylinder(
            new Vector3(-railSeparation, railCenterY, 0f),
            new Vector3( railSeparation, railCenterY, 0f),
            0.055f, 5, shape => {
                shape.Swatch = TrackRailSwatch.Main;
                shape.Specular = railSpecular;
            });

        return part;
    }
}
