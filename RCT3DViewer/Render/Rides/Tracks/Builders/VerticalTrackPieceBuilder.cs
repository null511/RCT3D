using RCT3D.Interop.Models;
using System.Numerics;

namespace RCT3D.Render.Rides.Tracks.Builders;

internal sealed class VerticalTrackPieceBuilder(RctTrackElementType pieceType) : TrackPieceMeshBuilder(pieceType)
{
    public override bool RequiresCompletePiece => true;

    public override void Add(in RctTrackElementData track, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette, int lod) =>
        throw new InvalidOperationException("Vertical track geometry must be built from a complete piece.");

    public override void AddPiece(ReadOnlySpan<RctTrackElementData> tracks, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette, int lod)
    {
        if (tracks.IsEmpty || tracks[0].Sequence != 0) return;

        var first = tracks[0];
        var (startVertical, endVertical) = PieceType switch {
            RctTrackElementType.Up90 => (true, true),
            RctTrackElementType.ReverseFreefallVertical => (true, true),
            RctTrackElementType.Down90 => (true, true),
            RctTrackElementType.AirThrustVerticalDown => (true, true),
            RctTrackElementType.Up60ToUp90 => (false, true),
            RctTrackElementType.Down60ToDown90 => (false, true),
            RctTrackElementType.Up90ToUp60 => (true, false),
            RctTrackElementType.Down90ToDown60 => (true, false),
            _ => throw new InvalidOperationException($"Unsupported vertical track piece: {PieceType}."),
        };
        var direction = TrackCenterlineGeometry.GetTrackDirection(
            TrackCenterlineGeometry.CombineDirection(first.Direction, first.RotationBegin));
        var centerTrack = first;
        if (PieceType == RctTrackElementType.ReverseFreefallVertical) {
            var hasTrackTile = false;
            foreach (ref readonly var candidate in tracks) {
                if (candidate.Sequence != 1) continue;

                centerTrack = candidate;
                hasTrackTile = true;
                break;
            }

            if (!hasTrackTile) return;
        }

        var center = TrackCenterlineGeometry.GetTileCenter(centerTrack);
        var halfTile = WorldUnits.TileSize * 0.5f;
        var start = startVertical ? center : center - direction * halfTile;
        var end = endVertical ? center : center + direction * halfTile;
        var originHeight = first.BaseHeight - first.SequenceOffsetZ;
        start.Y = (originHeight + first.SplineZBegin) * WorldUnits.HeightPerBaseUnit;
        end.Y = (originHeight + first.SplineZEnd) * WorldUnits.HeightPerBaseUnit;

        var verticalDirection = end.Y >= start.Y ? Vector3.UnitY : -Vector3.UnitY;
        var slopeDirection = Vector3.Normalize(direction + verticalDirection * Pitch.Slope60);
        var startTangent = startVertical ? verticalDirection : slopeDirection;
        var endTangent = endVertical ? verticalDirection : slopeDirection;
        var controlLength = Vector3.Distance(start, end) * 0.4f;
        if (startVertical)
            start.Y += TrackCenterlineGeometry.VerticalInvertedAnchorOffset;
        if (endVertical)
            end.Y += TrackCenterlineGeometry.VerticalInvertedAnchorOffset;
        var rollBegin = TrackCenterlineGeometry.GetRollRadians(first.RollBegin, geometry.TrackBankAngleDegrees);
        var rollEnd = TrackCenterlineGeometry.GetRollRadians(first.RollEnd, geometry.TrackBankAngleDegrees);
        var preferredSide = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, direction));

        var points = startVertical && endVertical
            ? new[] { start, end }
            : TrackCenterlineGeometry.CreateCubicCurvePoints(
                start, end, startTangent, endTangent, controlLength,
                TrackLod.SubdivisionsPerTile(lod));

        TrackCenterlineGeometry.AddVerticallyAlignedParts(first, geometry, points, partGenerators, palette, lod,
            startVertical, endVertical,
            rollBegin,
            rollEnd,
            startTangent,
            endTangent,
            preferredSide);
    }
}
