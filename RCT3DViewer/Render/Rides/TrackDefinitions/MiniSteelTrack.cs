using RCT3D.Render.Rides.Tracks;
using System.Numerics;

namespace RCT3D.Render.Rides.TrackDefinitions;

internal class MiniSteelTrack
{
    public const float CenterlineHeight = 0.5f;

    private const float RailHalfSeparation = 0.42f;
    private const float RailCenterY = 0.0f;

    private const float BraceRadius = 0.055f;

    private static readonly TrackRailSpecularData railSpecular = new(80, 80);


    public static TrackPart BuildStructure(int lod)
    {
        var part = new TrackPart();

        if (lod < 2) {
            part.BraceInterval = 0.8f;

            var braceQuality = lod == 0 ? 5 : 3;

            part.AppendBracePart.Cylinder(
                new Vector3(-RailHalfSeparation, RailCenterY, 0f),
                new Vector3( RailHalfSeparation, RailCenterY, 0f),
                BraceRadius, braceQuality, shape => {
                    shape.Swatch = TrackRailSwatch.Main;
                    shape.Specular = railSpecular;
                });
        }

        return part;
    }
}
