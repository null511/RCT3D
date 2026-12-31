using RCT3D.Interop.Models;
using System.Numerics;

namespace RCT3D.Render.Rides.Tracks.Builders;

internal sealed class HalfLoopTrackPieceBuilder(RctTrackElementType pieceType) : TrackPieceMeshBuilder(pieceType)
{
    public override bool RequiresCompletePiece => true;

    public TrackPieceShape? Shape { get; init; }

    public override void Add(in RctTrackElementData track, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette, int lod) =>
        throw new InvalidOperationException("Half-loop geometry must be built from a complete piece.");

    public override void AddPiece(ReadOnlySpan<RctTrackElementData> tracks, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette, int lod)
    {
        if (tracks.IsEmpty) return;

        var first = tracks[0];
        var last = tracks[^1];
        var startHeading = TrackCenterlineGeometry.CombineDirection(first.Direction, first.RotationBegin);
        var endHeading = TrackCenterlineGeometry.CombineDirection(first.Direction, first.RotationEnd);
        var startDirection = TrackCenterlineGeometry.GetTrackDirection(startHeading);
        var endDirection = TrackCenterlineGeometry.GetTrackDirection(endHeading);
        var halfTile = WorldUnits.TileSize * 0.5f;
        var startOffset = (startHeading & 4) != 0 ? Vector3.Zero : startDirection * halfTile;
        var endOffset = (endHeading & 4) != 0 ? Vector3.Zero : endDirection * halfTile;
        var start = TrackCenterlineGeometry.GetTileCenter(first) - startOffset;
        var end = TrackCenterlineGeometry.GetTileCenter(last) + endOffset;
        var originHeight = (first.BaseHeight - first.SequenceOffsetZ) * WorldUnits.HeightPerBaseUnit;
        start.Y = originHeight + first.SplineZBegin * WorldUnits.HeightPerBaseUnit;
        end.Y = originHeight + first.SplineZEnd * WorldUnits.HeightPerBaseUnit;

        var isUp = PieceType is RctTrackElementType.HalfLoopUp;
        var startTangent = isUp
            ? Vector3.Normalize(startDirection + Vector3.UnitY * Pitch.Slope25)
            : startDirection;
        var endTangent = isUp
            ? endDirection
            : Vector3.Normalize(endDirection - Vector3.UnitY * Pitch.Slope25);
        var preferredSide = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, startDirection));
        if (!isUp)
            preferredSide = -preferredSide;
        var shape = Shape ?? TrackPieceShape.GetRuntime(TrackPieceShape.HalfLoopFileName);
        shape.Validate();
        var controlLength = Vector3.Distance(start, end) * shape.LowerHandleRatio;
        var upperControlLength = Vector3.Distance(start, end) * shape.UpperHandleRatio;
        if (isUp)
            end.Y += geometry.InvertedAnchorOffset;
        else
            start.Y += geometry.InvertedAnchorOffset;
        var points = TrackCenterlineGeometry.CreateLoopCurvePoints(
            start, end, startTangent, endTangent,
            isUp ? controlLength : upperControlLength,
            isUp ? upperControlLength : controlLength,
            tracks.Length * TrackLod.SubdivisionsPerTile(lod), geometry, preferredSide);

        TrackCenterlineGeometry.AddParts(first, geometry, points, partGenerators, palette, lod,
            startTangent: startTangent,
            endTangent: endTangent,
            preferredSide: preferredSide);
    }
}
