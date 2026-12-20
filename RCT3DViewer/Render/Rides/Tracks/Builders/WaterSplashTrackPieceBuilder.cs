using RCT3D.Interop.Models;
using RCT3D.Render.Terrain;
using System.Numerics;

namespace RCT3D.Render.Rides.Tracks.Builders;

internal sealed class WaterSplashTrackPieceBuilder() : TrackPieceMeshBuilder(RctTrackElementType.WaterSplash)
{
    public override bool RequiresCompletePiece => true;

    public override void Add(in RctTrackElementData track, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette, int lod) =>
        throw new InvalidOperationException("Water splash geometry must be built from a complete piece.");

    public override void AddPiece(ReadOnlySpan<RctTrackElementData> tracks, TrackMeshGeometry geometry, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> palette, int lod)
    {
        if (tracks.IsEmpty) return;

        var first = tracks[0];
        var last = tracks[^1];
        var direction = TrackCenterlineGeometry.GetDirection(first.Direction);
        var halfTile = WorldUnits.TileSize * 0.5f;
        var start = TrackCenterlineGeometry.GetTileCenter(first) - direction * halfTile;
        var end = TrackCenterlineGeometry.GetTileCenter(last) + direction * halfTile;
        var originHeight = (first.BaseHeight - first.SequenceOffsetZ) * WorldUnits.HeightPerBaseUnit;
        start.Y = originHeight + first.SplineZBegin * WorldUnits.HeightPerBaseUnit;
        end.Y = originHeight + first.SplineZEnd * WorldUnits.HeightPerBaseUnit;

        var dip = Vector3.UnitY * (8.0f * WorldUnits.NativeUnit);
        var bottomStart = Vector3.Lerp(start, end, 0.4f) - dip;
        var bottomEnd = Vector3.Lerp(start, end, 0.6f) - dip;
        var controlLength = Vector3.Distance(start, end) * 0.4f * 0.5398f;
        var subdivisions = 2 * TrackLod.SubdivisionsPerTile(lod);
        var descent = TrackCenterlineGeometry.CreateCubicCurvePoints(
            start, bottomStart, direction, direction, controlLength, subdivisions);
        var ascent = TrackCenterlineGeometry.CreateCubicCurvePoints(
            bottomEnd, end, direction, direction, controlLength, subdivisions);
        var points = new Vector3[2 * subdivisions + 2];
        descent.CopyTo(points, 0);
        ascent.CopyTo(points, descent.Length);

        TrackCenterlineGeometry.AddParts(first, geometry, points, partGenerators, palette, lod,
            startTangent: direction, endTangent: direction);
    }

    public override void AddWaterPiece(ReadOnlySpan<RctTrackElementData> tracks, WaterPlaneMeshGeometry geometry)
    {
        if (tracks.IsEmpty) return;

        var first = tracks[0];
        var height = (first.BaseHeight - first.SequenceOffsetZ) * WorldUnits.HeightPerBaseUnit
            + WorldUnits.TileSize * 0.5f + TerrainMeshBuilder.WaterPlaneVerticalOffset;
        foreach (ref readonly var track in tracks)
            geometry.AddTile(track.TileX, track.TileY, height);
    }
}
