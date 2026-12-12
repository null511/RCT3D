using RCT3D.Interop.Models;

namespace RCT3D.Render.Rides.Tracks;

internal readonly record struct TrackCenterlineKey(
    ushort RideId, RctTrackElementType TrackType, byte Direction, int TileX, int TileY, int BaseHeight);

internal sealed class TrackCenterlineIndex
{
    public static readonly TrackCenterlineIndex Empty = new([]);

    private readonly Dictionary<TrackCenterlineKey, TrackCenterlinePath> paths = new();

    public TrackCenterlineIndex(ReadOnlySpan<TrackCenterlinePiece> pieces)
    {
        foreach (ref readonly var piece in pieces) {
            foreach (ref readonly var sequence in piece.Sequences.AsSpan()) {
                var key = new TrackCenterlineKey(
                    piece.RideId, piece.TrackType, piece.Direction, sequence.TileX, sequence.TileY, sequence.BaseHeight);
                paths.TryAdd(key, sequence.Path);
            }
        }
    }

    public bool TryGetPath(in TrackCenterlineKey key, out TrackCenterlinePath path) => paths.TryGetValue(key, out path);
}
