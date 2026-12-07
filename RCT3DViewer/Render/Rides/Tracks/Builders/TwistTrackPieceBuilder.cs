using System.Numerics;
using RCT3D.Interop.Models;

namespace RCT3D.Render.Rides.Tracks.Builders;

internal sealed class TwistTrackPieceBuilder(RctTrackElementType pieceType) : TrackPieceMeshBuilder(pieceType)
{
    private const float HalfTwist = MathF.PI;

    public override bool RequiresCompletePiece => true;

    public override void Add(in RctTrackElementData track, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> paletteEntries) =>
        throw new InvalidOperationException("Twist track geometry must be built from a complete piece.");

    public override void AddPiece(ReadOnlySpan<RctTrackElementData> tracks, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> paletteEntries)
    {
        if (tracks.IsEmpty) return;

        var first = tracks[0];
        var last = tracks[^1];
        var startHeading = TrackCenterlineGeometry.CombineDirection(first.Direction, first.RotationBegin);
        var endHeading = TrackCenterlineGeometry.CombineDirection(first.Direction, first.RotationEnd);
        var startDirection = TrackCenterlineGeometry.GetTrackDirection(startHeading);
        var endDirection = TrackCenterlineGeometry.GetTrackDirection(endHeading);
        var halfTile = WorldUnits.TileSize * 0.5f;
        var start = TrackCenterlineGeometry.GetTileCenter(first) - startDirection * halfTile;
        var end = TrackCenterlineGeometry.GetTileCenter(last) + endDirection * halfTile;
        var startHeight = (first.BaseHeight - first.SequenceOffsetZ) * WorldUnits.HeightPerBaseUnit;
        var endHeight = (last.BaseHeight - last.SequenceOffsetZ) * WorldUnits.HeightPerBaseUnit;
        start.Y = startHeight + first.SplineZBegin * WorldUnits.HeightPerBaseUnit;
        end.Y = endHeight + last.SplineZEnd * WorldUnits.HeightPerBaseUnit;

        var controlLength = Vector3.Distance(start, end) / 3.0f;
        var (startRoll, endRoll) = PieceType switch {
            RctTrackElementType.LeftTwistDownToUp
                or RctTrackElementType.LeftFlyerTwistUp
                or RctTrackElementType.LeftFlyerTwistDown => (0.0f, HalfTwist),
            RctTrackElementType.RightTwistDownToUp
                or RctTrackElementType.RightFlyerTwistUp
                or RctTrackElementType.RightFlyerTwistDown => (0.0f, -HalfTwist),
            RctTrackElementType.LeftTwistUpToDown => (-HalfTwist, 0.0f),
            RctTrackElementType.RightTwistUpToDown => (HalfTwist, 0.0f),
            _ => throw new InvalidOperationException($"Unsupported twist track piece: {PieceType}."),
        };
        if (MathF.Abs(startRoll) > MathF.PI / 2.0f)
            start.Y += TrackCenterlineGeometry.VerticalInvertedAnchorOffset;
        if (MathF.Abs(endRoll) > MathF.PI / 2.0f)
            end.Y += TrackCenterlineGeometry.VerticalInvertedAnchorOffset;
        var centerline = TrackCenterlineGeometry.CreateCubicCurvePoints(
            start,
            end,
            startDirection,
            endDirection,
            controlLength,
            tracks.Length * TrackCenterlineGeometry.CurveSubdivisionsPerTile);

        TrackCenterlineGeometry.AddParts(
            first,
            geometry,
            centerline,
            partGenerators,
            paletteEntries,
            startTangent: startDirection,
            endTangent: endDirection,
            rollBegin: startRoll,
            rollEnd: endRoll,
            smoothRollTransition: true);
    }
}
