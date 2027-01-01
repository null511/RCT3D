using RCT3D.Interop.Models;

namespace RCT3D.Render.Rides.TrackDefinitions;

internal static class InvertedRollerCoasterTrack
{
    public static TrackPart BuildStructure(RctTrackElementData track, int lod)
    {
        var part = new TrackPart {
            BraceInterval = 0.6f,
        };

        // TODO: braces

        return part;
    }
}
