using RCT3D.Interop.Models;
using System.Numerics;

namespace RCT3D.Render.Rides.Tracks.Builders;

internal sealed class QuarterLoopTrackPieceBuilder(RctTrackElementType pieceType) : TrackPieceMeshBuilder(pieceType)
{
    public override bool RequiresCompletePiece => true;

    public TrackPieceShape? Shape { get; init; }

    public override void Add(in RctTrackElementData track, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette, int lod) =>
        throw new InvalidOperationException("Quarter-loop geometry must be built from a complete piece.");

    public override void AddPiece(ReadOnlySpan<RctTrackElementData> tracks, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette, int lod)
    {
        if (tracks.IsEmpty) return;

        var first = tracks[0];
        var isUp = PieceType is RctTrackElementType.Up90ToInvertedFlatQuarterLoop
            or RctTrackElementType.MultiDimUp90ToInvertedFlatQuarterLoop
            or RctTrackElementType.MultiDimInvertedUp90ToFlatQuarterLoop;
        var startDirection = TrackCenterlineGeometry.GetTrackDirection(
            TrackCenterlineGeometry.CombineDirection(first.Direction, first.RotationBegin));
        var endDirection = TrackCenterlineGeometry.GetTrackDirection(
            TrackCenterlineGeometry.CombineDirection(first.Direction, first.RotationEnd));
        var halfTile = WorldUnits.TileSize * 0.5f;
        var start = TrackCenterlineGeometry.GetTileCenter(first);
        var end = TrackCenterlineGeometry.GetTileCenter(tracks[^1]);
        if (isUp)
            end += endDirection * halfTile;
        else {
            start -= startDirection * halfTile;
            // The final sequence is the virtual tile before the vertical endpoint.
            end += endDirection * WorldUnits.TileSize;
        }
        var originHeight = (first.BaseHeight - first.SequenceOffsetZ) * WorldUnits.HeightPerBaseUnit;
        start.Y = originHeight + first.SplineZBegin * WorldUnits.HeightPerBaseUnit;
        end.Y = originHeight + first.SplineZEnd * WorldUnits.HeightPerBaseUnit;
        var startsInvertedFlat = PieceType is RctTrackElementType.InvertedFlatToDown90QuarterLoop;
        if (isUp)
            start.Y += geometry.VerticalAnchorOffset;
        else if (startsInvertedFlat)
            start.Y += geometry.InvertedAnchorOffset;
        end.Y += isUp ? geometry.InvertedAnchorOffset : geometry.VerticalAnchorOffset;

        var startTangent = isUp ? Vector3.UnitY : startDirection;
        var endTangent = isUp ? endDirection : -Vector3.UnitY;
        var preferredSide = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, startDirection));
        if (startsInvertedFlat)
            preferredSide = -preferredSide;
        var shape = Shape ?? TrackPieceShape.GetRuntime(TrackPieceShape.QuarterLoopFileName);
        shape.Validate();
        var chordLength = Vector3.Distance(start, end);
        var lower = chordLength * shape.LowerHandleRatio;
        var upper = chordLength * shape.UpperHandleRatio;
        var points = TrackCenterlineGeometry.CreateCubicCurvePoints(
            start, end, startTangent, endTangent, isUp ? lower : upper, isUp ? upper : lower,
            Math.Max(tracks.Length * TrackLod.SubdivisionsPerTile(lod), TrackLod.MinimumSubdivisions(lod, 32)));

        TrackCenterlineGeometry.AddVerticallyAlignedParts(first, geometry, points, partGenerators, palette, lod,
            startVertical: isUp, endVertical: !isUp,
            startTangent: startTangent, endTangent: endTangent, preferredSide: preferredSide);
    }
}
