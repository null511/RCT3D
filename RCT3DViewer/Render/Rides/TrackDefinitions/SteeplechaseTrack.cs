using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;
using System.Numerics;

namespace RCT3D.Render.Rides.TrackDefinitions;

internal static class SteeplechaseTrack
{
    private static readonly TrackRailSpecularData paintSpecular = new(100, 20);


    public static TrackPart BuildStructure(RctTrackElementData track, int lod)
    {
        var part = new TrackPart {
            BraceInterval = 0.6f,
        };

        part.AppendBracePart.Cylinder(
            new Vector3(0f, -0.2f, 0f),
            new Vector3(0f,  0.2f, 0f),
            0.06f, 4, shape => {
                shape.Swatch = TrackRailSwatch.Alternate;
                shape.Specular = paintSpecular;
            });

        return part;
    }
}
