using RCT3D.Interop.Models;
using System.Numerics;

namespace RCT3D.Render.Rides.Tracks.Builders;

internal sealed class VerticalLoopTrackPieceBuilder(RctTrackElementType pieceType) : TrackPieceMeshBuilder(pieceType)
{
    private const float SlopedSectionLength = 0.2f;

    public override bool RequiresCompletePiece => true;

    // Lower is the entry/exit handle and upper is the apex handle.
    public TrackPieceShape? Shape { get; init; }

    public override void Add(in RctTrackElementData track, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette, int lod) =>
        throw new InvalidOperationException("Vertical loop geometry must be built from a complete piece.");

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

        var loopHeightBaseUnits = 0;
        foreach (ref readonly var track in tracks)
            loopHeightBaseUnits = Math.Max(loopHeightBaseUnits, track.SequenceOffsetZ);

        if (loopHeightBaseUnits <= 0)
            throw new InvalidDataException($"Vertical loop {PieceType} has no positive sequence height.");

        var loopHeight = (loopHeightBaseUnits + 2.0f) * WorldUnits.HeightPerBaseUnit;
        var horizontalDirection = Vector3.Normalize(startDirection + endDirection);
        var preferredSide = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, horizontalDirection));
        var startTangent = Vector3.Normalize(startDirection + Vector3.UnitY * Pitch.Slope25);
        var endTangent = Vector3.Normalize(endDirection - Vector3.UnitY * Pitch.Slope25);
        var loopStart = start + startTangent * SlopedSectionLength;
        var loopEnd = end - endTangent * SlopedSectionLength;
        var slopeSubdivisions = Math.Max(1, (int)MathF.Ceiling(
            SlopedSectionLength / WorldUnits.TileSize * TrackLod.SubdivisionsPerTile(lod)));
        var curveSubdivisions = Math.Max(4, tracks.Length * TrackLod.SubdivisionsPerTile(lod) / 2);
        var apex = (loopStart + loopEnd) * 0.5f + Vector3.UnitY * loopHeight;
        var entryChordLength = Vector3.Distance(loopStart, apex);
        var exitChordLength = Vector3.Distance(apex, loopEnd);
        apex.Y += geometry.InvertedAnchorOffset;
        var shape = Shape ?? TrackPieceShape.GetRuntime(TrackPieceShape.VerticalLoopFileName);
        shape.Validate();
        var entry = TrackCenterlineGeometry.CreateLoopCurvePoints(
            loopStart, apex, startTangent, -horizontalDirection,
            entryChordLength * shape.LowerHandleRatio, entryChordLength * shape.UpperHandleRatio, curveSubdivisions,
            geometry, preferredSide);
        var exit = TrackCenterlineGeometry.CreateLoopCurvePoints(
            apex, loopEnd, -horizontalDirection, endTangent,
            exitChordLength * shape.UpperHandleRatio, exitChordLength * shape.LowerHandleRatio, curveSubdivisions,
            geometry, preferredSide);
        var centerline = new List<Vector3>(2 * slopeSubdivisions + 2 * curveSubdivisions + 1);

        for (var i = 0; i <= slopeSubdivisions; i++)
            centerline.Add(Vector3.Lerp(start, loopStart, i / (float)slopeSubdivisions));

        AppendCurve(entry);
        AppendCurve(exit);

        for (var i = 1; i <= slopeSubdivisions; i++)
            centerline.Add(Vector3.Lerp(loopEnd, end, i / (float)slopeSubdivisions));

        TrackCenterlineGeometry.AddParts(first, geometry, centerline.ToArray(), partGenerators, palette, lod,
            startTangent: startTangent,
            endTangent: endTangent,
            preferredSide: preferredSide);

        void AppendCurve(Vector3[] curve)
        {
            for (var i = 1; i < curve.Length; i++)
                centerline.Add(curve[i]);
        }
    }
}