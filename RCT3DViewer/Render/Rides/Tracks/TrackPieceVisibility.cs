using RCT3D.Interop.Models;

namespace RCT3D.Render.Rides.Tracks;

internal readonly record struct TrackPieceKey(
    ushort RideId,
    RctRideType RideType,
    RctTrackElementType TrackType,
    int OriginTileX,
    int OriginTileY,
    byte Direction,
    int OriginBaseHeight)
{
    public static TrackPieceKey FromTrack(in RctTrackElementData track)
    {
        var x = (int)track.SequenceOffsetX;
        var y = (int)track.SequenceOffsetY;
        var offset = track.Direction switch {
            0 => (X: x, Y: y),
            1 => (X: y, Y: -x),
            2 => (X: -x, Y: -y),
            3 => (X: -y, Y: x),
            _ => throw new InvalidDataException($"OpenRCT2 returned invalid track direction {track.Direction}.")
        };

        return new TrackPieceKey(track.RideId, track.RideType, track.Part,
            track.TileX - offset.X, track.TileY - offset.Y, track.Direction,
            track.BaseHeight - track.SequenceOffsetZ);
    }
}

internal sealed class TrackPieceVisibility
{
    private readonly HashSet<TrackPieceKey> visiblePieces = new();

    public TrackPieceVisibility(ReadOnlySpan<RctTrackElementData> tracks)
    {
        foreach (ref readonly var track in tracks) {
            if (!track.IsInvisible)
                visiblePieces.Add(TrackPieceKey.FromTrack(track));
        }
    }

    public bool IsVisible(in RctTrackElementData track) => visiblePieces.Contains(TrackPieceKey.FromTrack(track));
}
