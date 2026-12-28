using RCT3D.Interop.Models;
using System.Numerics;

namespace RCT3D.Render.Rides.Tracks.Builders;

internal sealed class StraightTrackPieceBuilder(RctTrackElementType pieceType, float rise = 0f) : TrackPieceMeshBuilder(pieceType)
{
    public int Subdivisions { get; init; } = 1;

    public override void Add(in RctTrackElementData track, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> paletteEntries, int lod)
    {
        var direction = TrackCenterlineGeometry.GetDirection(track.Direction);
        var center = TrackCenterlineGeometry.GetTileCenter(track);
        var startHeight = (track.BaseHeight - track.SequenceOffsetZ + track.SplineZBegin) * WorldUnits.HeightPerBaseUnit;
        var endHeight = (track.BaseHeight - track.SequenceOffsetZ + track.SplineZEnd) * WorldUnits.HeightPerBaseUnit;

        var start = center - direction * (WorldUnits.TileSize * 0.5f) + Vector3.UnitY * startHeight;
        var end = center + direction * (WorldUnits.TileSize * 0.5f) + Vector3.UnitY * (endHeight + rise);
        var points = new Vector3[Subdivisions + 1];
        points[0] = start;
        points[^1] = end;
        for (var i = 1; i < Subdivisions; i++)
            points[i] = Vector3.Lerp(start, end, i / (float)Subdivisions);

        var tangent = Vector3.Normalize(end - start);

        TrackCenterlineGeometry.AddParts(track, geometry, points, partGenerators, paletteEntries, lod,
            TrackCenterlineGeometry.GetRollRadians(track.RollBegin, geometry.TrackBankAngleDegrees),
            TrackCenterlineGeometry.GetRollRadians(track.RollEnd, geometry.TrackBankAngleDegrees),
            startTangent: tangent, endTangent: tangent);
    }
}

internal sealed class BankedSlopeTrackPieceBuilder(RctTrackElementType pieceType) : TrackPieceMeshBuilder(pieceType)
{
    public override void Add(in RctTrackElementData track, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> paletteEntries, int lod)
    {
        var direction = TrackCenterlineGeometry.GetDirection(track.Direction);
        var center = TrackCenterlineGeometry.GetTileCenter(track);
        var start = center - direction * (WorldUnits.TileSize * 0.5f);
        var end = center + direction * (WorldUnits.TileSize * 0.5f);
        var originHeight = track.BaseHeight - track.SequenceOffsetZ;
        start.Y = (originHeight + track.SplineZBegin) * WorldUnits.HeightPerBaseUnit;
        end.Y = (originHeight + track.SplineZEnd) * WorldUnits.HeightPerBaseUnit;

        var startPitch = TrackCenterlineGeometry.GetPitchSlope(PieceType, atStart: true);
        var endPitch = TrackCenterlineGeometry.GetPitchSlope(PieceType, atStart: false);
        var startDirection = Vector3.Normalize(direction + Vector3.UnitY * startPitch);
        var endDirection = Vector3.Normalize(direction + Vector3.UnitY * endPitch);
        var points = TrackCenterlineGeometry.CreateCubicCurvePoints(start, end, startDirection, endDirection,
            WorldUnits.TileSize / 3.0f, TrackLod.SubdivisionsPerTile(lod));

        TrackCenterlineGeometry.AddParts(track, geometry, points, partGenerators, paletteEntries, lod,
            TrackCenterlineGeometry.GetRollRadians(track.RollBegin, geometry.TrackBankAngleDegrees),
            TrackCenterlineGeometry.GetRollRadians(track.RollEnd, geometry.TrackBankAngleDegrees),
            startTangent: startDirection, endTangent: endDirection,
            smoothRollTransition: track.RollBegin != track.RollEnd);
    }
}

internal sealed class LongBaseSlopeTrackPieceBuilder(RctTrackElementType pieceType, float startPitch, float endPitch) : TrackPieceMeshBuilder(pieceType)
{
    public override bool RequiresCompletePiece => true;

    public override void Add(in RctTrackElementData track, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> paletteEntries, int lod) =>
        throw new InvalidOperationException("Long-base slope geometry must be built from a complete piece.");

    public override void AddPiece(ReadOnlySpan<RctTrackElementData> tracks, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> paletteEntries, int lod)
    {
        if (tracks.IsEmpty) return;

        var first = tracks[0];
        var last = tracks[^1];
        var startDirection = TrackCenterlineGeometry.GetTrackDirection(
            TrackCenterlineGeometry.CombineDirection(first.Direction, first.RotationBegin));
        var endDirection = TrackCenterlineGeometry.GetTrackDirection(
            TrackCenterlineGeometry.CombineDirection(first.Direction, first.RotationEnd));
        var halfTile = WorldUnits.TileSize * 0.5f;
        var start = TrackCenterlineGeometry.GetTileCenter(first) - startDirection * halfTile;
        var end = TrackCenterlineGeometry.GetTileCenter(last) + endDirection * halfTile;
        var originHeight = (first.BaseHeight - first.SequenceOffsetZ) * WorldUnits.HeightPerBaseUnit;
        start.Y = originHeight + first.SplineZBegin * WorldUnits.HeightPerBaseUnit;
        end.Y = originHeight + first.SplineZEnd * WorldUnits.HeightPerBaseUnit;

        var startTangent = Vector3.Normalize(startDirection + Vector3.UnitY * startPitch);
        var endTangent = Vector3.Normalize(endDirection + Vector3.UnitY * endPitch);
        var points = TrackCenterlineGeometry.CreateCubicCurvePoints(
            start, end, startTangent, endTangent, Vector3.Distance(start, end) * 0.4f,
            tracks.Length * TrackLod.SubdivisionsPerTile(lod));

        TrackCenterlineGeometry.AddParts(first, geometry, points, partGenerators, paletteEntries, lod,
            startTangent: startTangent, endTangent: endTangent);
    }
}

internal sealed class SlopeTrackPieceBuilder(RctTrackElementType pieceType, float startPitch, float endPitch)
    : TrackPieceMeshBuilder(pieceType)
{
    public override bool RequiresCompletePiece => true;

    public override void Add(in RctTrackElementData track, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> paletteEntries, int lod)
    {
        var direction = TrackCenterlineGeometry.GetDirection(track.Direction);
        var center = TrackCenterlineGeometry.GetTileCenter(track);
        var halfTile = WorldUnits.TileSize * 0.5f;
        var start = center - direction * halfTile;
        var end = center + direction * halfTile;
        var originHeight = track.BaseHeight - track.SequenceOffsetZ;
        start.Y = (originHeight + track.SplineZBegin) * WorldUnits.HeightPerBaseUnit;
        end.Y = (originHeight + track.SplineZEnd) * WorldUnits.HeightPerBaseUnit;

        Vector3[] points;
        Vector3 startTangent;
        Vector3 endTangent;
        if (startPitch != endPitch) {
            var startDirection = Vector3.Normalize(direction + Vector3.UnitY * startPitch);
            var endDirection = Vector3.Normalize(direction + Vector3.UnitY * endPitch);
            startTangent = startDirection;
            endTangent = endDirection;
            points = TrackCenterlineGeometry.CreateCubicCurvePoints(
                start, end, startDirection, endDirection, WorldUnits.TileSize / 3.0f,
                TrackLod.SubdivisionsPerTile(lod));
        }
        else {
            points = [start, end];
            startTangent = Vector3.Normalize(end - start);
            endTangent = startTangent;
        }

        TrackCenterlineGeometry.AddParts(track, geometry, points, partGenerators, paletteEntries, lod,
            TrackCenterlineGeometry.GetRollRadians(track.RollBegin, geometry.TrackBankAngleDegrees),
            TrackCenterlineGeometry.GetRollRadians(track.RollEnd, geometry.TrackBankAngleDegrees),
            startTangent: startTangent, endTangent: endTangent);
    }

}
