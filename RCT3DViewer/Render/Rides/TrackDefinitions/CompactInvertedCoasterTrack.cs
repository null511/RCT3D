using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;
using System.Numerics;

namespace RCT3D.Render.Rides.TrackDefinitions;

internal static class CompactInvertedCoasterTrack
{
    private static readonly TrackRailSpecularData paintSpecular = new(100, 0);


    public static TrackPart BuildStructure(RctTrackElementData track, int lod)
    {
        const float railHalfSeparation = 0.6f;
        const float railCenterY = 0f;
        var part = new TrackPart {
            BraceInterval = 0.6f,
        };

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
