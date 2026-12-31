using RCT3D.Interop.Models;
using System.Numerics;

namespace RCT3D.Render.Rides.Tracks.Builders;

internal class CurveTrackPieceBuilder(RctTrackElementType pieceType) : TrackPieceMeshBuilder(pieceType)
{
    public override bool RequiresCompletePiece => true;

    public override void Add(in RctTrackElementData track, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> paletteEntries, int lod) =>
        throw new InvalidOperationException("Curved track geometry must be built from a complete piece.");

    protected virtual float GetRollBegin(in RctTrackElementData track, float bankAngleDegrees) => 0.0f;
    protected virtual float GetRollEnd(in RctTrackElementData track, float bankAngleDegrees) => 0.0f;
    protected virtual bool SmoothRollTransition => false;
    protected virtual (float Start, float End) GetControlLengths(Vector3 start, Vector3 end)
    {
        var length = Vector3.Distance(start, end) * 0.4f;
        return (length, length);
    }
    protected virtual int GetSubdivisions(int trackCount, int lod) => trackCount * TrackLod.SubdivisionsPerTile(lod);

    public override void AddPiece(ReadOnlySpan<RctTrackElementData> tracks, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> paletteEntries, int lod)
    {
        if (tracks.IsEmpty) return;

        var first = tracks[0];
        var last = tracks[^1];
        var pieceDirection = first.Direction;
        var startHeading = TrackCenterlineGeometry.CombineDirection(pieceDirection, first.RotationBegin);
        var endHeading = TrackCenterlineGeometry.CombineDirection(pieceDirection, first.RotationEnd);
        var startDirection = TrackCenterlineGeometry.GetTrackDirection(startHeading);
        var endDirection = TrackCenterlineGeometry.GetTrackDirection(endHeading);
        var startCenter = TrackCenterlineGeometry.GetTileCenter(first);
        var endCenter = TrackCenterlineGeometry.GetTileCenter(last);
        var halfTile = WorldUnits.TileSize * 0.5f;
        var startOffset = (startHeading & 4) != 0 ? Vector3.Zero : startDirection * halfTile;
        var endOffset = (endHeading & 4) != 0 ? Vector3.Zero : endDirection * halfTile;
        var start = startCenter - startOffset;
        var end = endCenter + endOffset;
        var originHeight = (first.BaseHeight - first.SequenceOffsetZ) * WorldUnits.HeightPerBaseUnit;
        start.Y = originHeight + first.SplineZBegin * WorldUnits.HeightPerBaseUnit;
        end.Y = originHeight + first.SplineZEnd * WorldUnits.HeightPerBaseUnit;

        var startPitch = TrackCenterlineGeometry.GetPitchSlope(PieceType, atStart: true);
        var endPitch = TrackCenterlineGeometry.GetPitchSlope(PieceType, atStart: false);
        var pitchedStartDirection = Vector3.Normalize(startDirection + Vector3.UnitY * startPitch);
        var pitchedEndDirection = Vector3.Normalize(endDirection + Vector3.UnitY * endPitch);
        var controlLengths = GetControlLengths(start, end);
        var rollBegin = GetRollBegin(first, geometry.TrackBankAngleDegrees);
        var rollEnd = GetRollEnd(first, geometry.TrackBankAngleDegrees);
        if (MathF.Abs(rollBegin) > MathF.PI / 2.0f)
            start.Y += geometry.InvertedAnchorOffset;
        if (MathF.Abs(rollEnd) > MathF.PI / 2.0f)
            end.Y += geometry.InvertedAnchorOffset;
        var points = TrackCenterlineGeometry.CreateCubicCurvePoints(start, end, pitchedStartDirection, pitchedEndDirection,
            controlLengths.Start, controlLengths.End, GetSubdivisions(tracks.Length, lod));

        TrackCenterlineGeometry.AddParts(first, geometry, points, partGenerators, paletteEntries, lod,
            rollBegin, rollEnd,
            startTangent: pitchedStartDirection, endTangent: pitchedEndDirection,
            smoothRollTransition: SmoothRollTransition);
    }
}

internal sealed class SteepQuarterTurnTrackPieceBuilder(RctTrackElementType pieceType) : CurveTrackPieceBuilder(pieceType)
{
    protected override int GetSubdivisions(int trackCount, int lod) =>
        Math.Max(trackCount * TrackLod.SubdivisionsPerTile(lod), TrackLod.MinimumSubdivisions(lod, 32));
}

internal sealed class BankedCurveTrackPieceBuilder(RctTrackElementType pieceType) : CurveTrackPieceBuilder(pieceType)
{
    protected override bool SmoothRollTransition => true;

    protected override float GetRollBegin(in RctTrackElementData track, float bankAngleDegrees) =>
        TrackCenterlineGeometry.GetRollRadians(track.RollBegin, bankAngleDegrees);
    protected override float GetRollEnd(in RctTrackElementData track, float bankAngleDegrees) =>
        TrackCenterlineGeometry.GetRollRadians(track.RollEnd, bankAngleDegrees);
}

internal sealed class CorkscrewTrackPieceBuilder(RctTrackElementType pieceType) : CurveTrackPieceBuilder(pieceType)
{
    private const float HalfTwist = MathF.PI;

    private bool IsUp => PieceType is RctTrackElementType.LeftCorkscrewUp
        or RctTrackElementType.RightCorkscrewUp
        or RctTrackElementType.LeftLargeCorkscrewUp
        or RctTrackElementType.RightLargeCorkscrewUp;
    private float SignedHalfTwist => PieceType is RctTrackElementType.LeftCorkscrewUp
        or RctTrackElementType.LeftCorkscrewDown
        or RctTrackElementType.LeftLargeCorkscrewUp
        or RctTrackElementType.LeftLargeCorkscrewDown
        ? HalfTwist
        : -HalfTwist;
    private bool IsLarge => PieceType is RctTrackElementType.LeftLargeCorkscrewUp
        or RctTrackElementType.RightLargeCorkscrewUp
        or RctTrackElementType.LeftLargeCorkscrewDown
        or RctTrackElementType.RightLargeCorkscrewDown;

    public TrackPieceShape? Shape { get; init; }

    protected override (float Start, float End) GetControlLengths(Vector3 start, Vector3 end)
    {
        var shape = Shape ?? TrackPieceShape.GetRuntime(IsLarge
            ? TrackPieceShape.LargeCorkscrewFileName
            : TrackPieceShape.CorkscrewFileName);
        shape.Validate();
        var chordLength = Vector3.Distance(start, end);
        var lower = chordLength * shape.LowerHandleRatio;
        var upper = chordLength * shape.UpperHandleRatio;
        return IsUp ? (lower, upper) : (upper, lower);
    }

    protected override float GetRollBegin(in RctTrackElementData track, float bankAngleDegrees) => IsUp ? 0.0f : SignedHalfTwist;
    protected override float GetRollEnd(in RctTrackElementData track, float bankAngleDegrees) => IsUp ? SignedHalfTwist : 0.0f;
    protected override bool SmoothRollTransition => true;
}

internal sealed class ZeroGRollTrackPieceBuilder(RctTrackElementType pieceType) : CurveTrackPieceBuilder(pieceType)
{
    private bool IsUp => PieceType is RctTrackElementType.LeftZeroGRollUp
        or RctTrackElementType.RightZeroGRollUp
        or RctTrackElementType.LeftLargeZeroGRollUp
        or RctTrackElementType.RightLargeZeroGRollUp;
    private float SignedHalfTwist => PieceType is RctTrackElementType.LeftZeroGRollUp
        or RctTrackElementType.LeftZeroGRollDown
        or RctTrackElementType.LeftLargeZeroGRollUp
        or RctTrackElementType.LeftLargeZeroGRollDown
        ? MathF.PI
        : -MathF.PI;

    protected override float GetRollBegin(in RctTrackElementData track, float bankAngleDegrees) =>
        IsUp ? 0.0f : -SignedHalfTwist;
    protected override float GetRollEnd(in RctTrackElementData track, float bankAngleDegrees) =>
        IsUp ? SignedHalfTwist : 0.0f;
    protected override bool SmoothRollTransition => true;
    protected override int GetSubdivisions(int trackCount, int lod) =>
        Math.Max(base.GetSubdivisions(trackCount, lod), TrackLod.MinimumSubdivisions(lod, 32));
}

internal class DiagonalTrackPieceBuilder(RctTrackElementType pieceType) : CurveTrackPieceBuilder(pieceType)
{
    protected override float GetRollBegin(in RctTrackElementData track, float bankAngleDegrees) =>
        TrackCenterlineGeometry.GetRollRadians(track.RollBegin, bankAngleDegrees);
    protected override float GetRollEnd(in RctTrackElementData track, float bankAngleDegrees) =>
        TrackCenterlineGeometry.GetRollRadians(track.RollEnd, bankAngleDegrees);

    public override void AddPiece(ReadOnlySpan<RctTrackElementData> tracks, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> paletteEntries, int lod)
    {
        if (tracks.IsEmpty) return;

        var first = tracks[0];
        var last = tracks[^1];

        var startHeading = TrackCenterlineGeometry.CombineDirection(first.Direction, first.RotationBegin);
        var endHeading = TrackCenterlineGeometry.CombineDirection(first.Direction, first.RotationEnd);
        var startDirection = TrackCenterlineGeometry.GetTrackDirection(startHeading);
        var endDirection = TrackCenterlineGeometry.GetTrackDirection(endHeading);
        var start = TrackCenterlineGeometry.GetTileCenter(first);
        var end = TrackCenterlineGeometry.GetTileCenter(last);
        var originHeight = (first.BaseHeight - first.SequenceOffsetZ) * WorldUnits.HeightPerBaseUnit;
        start.Y = originHeight + first.SplineZBegin * WorldUnits.HeightPerBaseUnit;
        end.Y = originHeight + first.SplineZEnd * WorldUnits.HeightPerBaseUnit;
        var transitionPitches = TrackCenterlineGeometry.GetDiagonalSlopeTransitionPitches(PieceType);
        var horizontalDistance = Vector2.Distance(new Vector2(start.X, start.Z), new Vector2(end.X, end.Z));
        var risePerRun = horizontalDistance > float.Epsilon ? (end.Y - start.Y) / horizontalDistance : 0.0f;
        var startPitch = transitionPitches?.Start ?? risePerRun;
        var endPitch = transitionPitches?.End ?? risePerRun;
        var pitchedStartDirection = Vector3.Normalize(startDirection + Vector3.UnitY * startPitch);
        var pitchedEndDirection = Vector3.Normalize(endDirection + Vector3.UnitY * endPitch);
        Vector3[] points;
        if (startPitch == endPitch) {
            points = [start, end];
        }
        else {
            points = TrackCenterlineGeometry.CreateCubicCurvePoints(start, end, pitchedStartDirection, pitchedEndDirection,
                Vector3.Distance(start, end) * 0.4f, tracks.Length * TrackLod.SubdivisionsPerTile(lod));
        }

        TrackCenterlineGeometry.AddParts(first, geometry, points, partGenerators, paletteEntries, lod,
            TrackCenterlineGeometry.GetRollRadians(first.RollBegin, geometry.TrackBankAngleDegrees),
            TrackCenterlineGeometry.GetRollRadians(first.RollEnd, geometry.TrackBankAngleDegrees),
            startTangent: pitchedStartDirection, endTangent: pitchedEndDirection,
            smoothRollTransition: first.RollBegin != first.RollEnd);
    }
}

internal sealed class DiagonalFlatTrackPieceBuilder() : DiagonalTrackPieceBuilder(RctTrackElementType.DiagFlat);

internal sealed class HelixTrackPieceBuilder(RctTrackElementType pieceType) : CurveTrackPieceBuilder(pieceType)
{
    private readonly RctTrackElementType pieceType = pieceType;

    public override void AddPiece(ReadOnlySpan<RctTrackElementData> tracks, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> paletteEntries, int lod)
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

        var turnLeft = pieceType is RctTrackElementType.LeftHalfBankedHelixUpSmall
            or RctTrackElementType.LeftHalfBankedHelixDownSmall
            or RctTrackElementType.LeftHalfBankedHelixUpLarge
            or RctTrackElementType.LeftHalfBankedHelixDownLarge;

        var centerline = TrackCenterlineGeometry.CreateSemicirclePoints(
            start, end, startDirection, endDirection, turnLeft, tracks.Length * TrackLod.SubdivisionsPerTile(lod));

        TrackCenterlineGeometry.AddParts(first, geometry, centerline, partGenerators, paletteEntries, lod,
            TrackCenterlineGeometry.GetRollRadians(first.RollBegin, geometry.TrackBankAngleDegrees),
            TrackCenterlineGeometry.GetRollRadians(first.RollEnd, geometry.TrackBankAngleDegrees),
            startTangent: startDirection, endTangent: endDirection);
    }
}
