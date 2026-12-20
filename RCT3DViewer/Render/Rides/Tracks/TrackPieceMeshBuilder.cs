using System.Numerics;
using RCT3D.Interop.Models;

namespace RCT3D.Render.Rides.Tracks;

internal interface ITrackPieceMeshBuilder
{
    RctTrackElementType PieceType { get; }
    bool RequiresCompletePiece { get; }

    void Add(in RctTrackElementData track, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette, int lod);
    void AddPiece(ReadOnlySpan<RctTrackElementData> tracks, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette, int lod);
    void AddWaterPiece(ReadOnlySpan<RctTrackElementData> tracks, WaterPlaneMeshGeometry geometry);
}

internal abstract class TrackPieceMeshBuilder(RctTrackElementType pieceType) : ITrackPieceMeshBuilder
{
    public RctTrackElementType PieceType { get; } = pieceType;
    public virtual bool RequiresCompletePiece => false;

    public abstract void Add(in RctTrackElementData track, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette, int lod);

    public virtual void AddPiece(ReadOnlySpan<RctTrackElementData> tracks, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette, int lod)
    {
        foreach (ref readonly var track in tracks)
            Add(in track, geometry, partGenerators, palette, lod);
    }

    public virtual void AddWaterPiece(ReadOnlySpan<RctTrackElementData> tracks, WaterPlaneMeshGeometry geometry) { }
}

internal interface ITrackPartGenerator
{
    void Add(in RctTrackElementData track, TrackMeshGeometry geometry, ReadOnlySpan<Vector3> centerline, ReadOnlySpan<RctPaletteEntry> palette, float rollBegin, float rollEnd, Vector3? startTangent, Vector3? endTangent, Vector3? preferredSide, bool smoothRollTransition, int lod);

    float GetMaximumProfileProjection(in RctTrackElementData track, Vector3 direction, TrackCenterlineFrame frame, int lod) => float.NegativeInfinity;
}
