using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;
using System.Numerics;

namespace RCT3D.Render.Rides.TrackDefinitions;

internal class ArrowTubularTrack
{
    private static readonly TrackRailSpecularData paintSpecular = new(100, 0);


    public static TrackPart BuildStructure(RctTrackElementData track, int lod)
    {
        const float railSeparation = 0.42f;

        var part = new TrackPart {
            BraceInterval = 0.6f,
        };

        if (lod < 2) {
            var braceQuality = lod == 0 ? 4 : 3;

            // center braces
            part.AppendBracePart.Cylinder(
                new Vector3(-railSeparation, -0.26f, 0f),
                new Vector3( railSeparation, -0.26f, 0f),
                0.06f, braceQuality, p => {
                    p.Swatch = TrackRailSwatch.Main;
                    p.Specular = paintSpecular;
                });

            // left brace
            part.AppendBracePart.Cylinder(
                new Vector3(-railSeparation, -0.26f, 0f),
                new Vector3(-railSeparation,  0.00f, 0f),
                0.06f, braceQuality, p => {
                    p.Swatch = TrackRailSwatch.Main;
                    p.Specular = paintSpecular;
                });

            // right brace
            part.AppendBracePart.Cylinder(
                new Vector3( railSeparation, -0.26f, 0f),
                new Vector3( railSeparation,  0.00f, 0f),
                0.06f, braceQuality, p => {
                    p.Swatch = TrackRailSwatch.Main;
                    p.Specular = paintSpecular;
                });
        }

        return part;
    }
}
