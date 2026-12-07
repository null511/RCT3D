using RCT3D.Interop.Models;

namespace RCT3D.Render.Rides.Tracks;

internal readonly record struct TrackPieceLocation(
    ushort RideId,
    RctRideType RideType,
    RctTrackElementType Part,
    int TileX,
    int TileY,
    int BaseHeight);

internal interface IDirectTrackMeshBuilder
{
    bool Supports(RctTrackElementType part);

    void AddPiece(
        ReadOnlySpan<RctTrackElementData> tracks,
        IReadOnlySet<TrackPieceLocation> pieceLocations,
        TrackMeshGeometry geometry,
        ReadOnlySpan<RctPaletteEntry> palette);
}
