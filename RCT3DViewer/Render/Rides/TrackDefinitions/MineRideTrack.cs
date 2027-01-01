using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;
using System.Numerics;

namespace RCT3D.Render.Rides.TrackDefinitions;

internal static class MineRideTrack
{
    private static readonly TrackRailSpecularData railSpecular = new(80, 20);


    public static TrackPart BuildStructure(RctTrackElementData track, int lod)
    {
        const float railSeparation = 0.42f;

        var part = new TrackPart {
            BraceInterval = 0.6f,
        };

        if (lod < 2) {
            var braceQuality = Math.Max(4 - lod, 3);

            part.AppendBracePart.Cylinder(
                new Vector3(-railSeparation, 0f, 0f),
                new Vector3( railSeparation, 0f, 0f),
                0.05f, braceQuality, shape => {
                    shape.Swatch = TrackRailSwatch.Main;
                    shape.Specular = railSpecular;
                });
        }

        return part;
    }
}
