using System.Numerics;
using RCT3D.Interop.Models;

namespace RCT3D.Render.Rides.Tracks;

internal interface ITrackPieceMeshBuilder
{
    RctTrackElementType PieceType { get; }
    bool RequiresCompletePiece { get; }

    void Add(in RctTrackElementData track, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette);
    void AddPiece(ReadOnlySpan<RctTrackElementData> tracks, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette);
}

internal abstract class TrackPieceMeshBuilder(RctTrackElementType pieceType) : ITrackPieceMeshBuilder
{
    public RctTrackElementType PieceType { get; } = pieceType;
    public virtual bool RequiresCompletePiece => false;

    public abstract void Add(in RctTrackElementData track, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette);

    public virtual void AddPiece(ReadOnlySpan<RctTrackElementData> tracks, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette)
    {
        foreach (ref readonly var track in tracks)
            Add(in track, geometry, partGenerators, palette);
    }
}

internal interface ITrackPartGenerator
{
    void Add(in RctTrackElementData track, TrackMeshGeometry geometry, ReadOnlySpan<Vector3> centerline, ReadOnlySpan<RctPaletteEntry> palette, float rollBegin, float rollEnd, Vector3? startTangent, Vector3? endTangent, Vector3? preferredSide, bool smoothRollTransition);

    float GetMaximumProfileProjection(in RctTrackElementData track, Vector3 direction, TrackCenterlineFrame frame) => float.NegativeInfinity;
}
