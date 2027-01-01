using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;

namespace RCT3D.Render.Rides.TrackDefinitions;

internal static class ChairliftTrack
{
    private static readonly TrackRgba8 RailColor = new(230, 230, 230, 255);
    private static readonly TrackRailSpecularData RailSpecular = new(80, 255);


    public static TrackPart Build(RctTrackElementData track, int lod)
    {
        const float railHalfSeparation = 0.93f;
        const float railCenterY = 0f;
        const float railRadius = 0.02f;

        var part = new TrackPart();

        //if (track.Part != RctTrackElementType.EndStation) {
            var quality = Math.Max(5 - lod, 3);

            part.AppendRailPart.Circle(-railHalfSeparation, railCenterY, railRadius, quality, shape => {
                shape.Color = RailColor;
                shape.Specular = RailSpecular;
            });

            part.AppendRailPart.Circle( railHalfSeparation, railCenterY, railRadius, quality, shape => {
                shape.Color = RailColor;
                shape.Specular = RailSpecular;
            });
        //}

        return part;
    }
}
