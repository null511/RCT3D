using RCT3D.Interop.Models;
using System.Collections.Concurrent;
using System.Numerics;

namespace RCT3D.Render.Rides.Tracks;

internal sealed class SweptRailProfileGenerator(Func<RctTrackElementData, int, IEnumerable<TrackRailProfileShape>> getRailParts) : ITrackPartGenerator
{
    private readonly ConcurrentDictionary<(RctTrackElementType TrackType, byte HasChainLift, int Lod), TrackRailProfileShape[]> partsByTrackType = new();

    public Func<RctTrackElementData, int, TrackPartVertexBuilder?>? GetVertexBuilder { get; init; }

    public void Add(in RctTrackElementData track, TrackMeshGeometry geometry, ReadOnlySpan<Vector3> centerline, ReadOnlySpan<RctPaletteEntry> palette, float rollBegin, float rollEnd, Vector3? startTangent, Vector3? endTangent, Vector3? preferredSide, bool smoothRollTransition, int lod)
    {
        var parts = GetParts(track, lod);
        if (parts.Length == 0) return;

        TrackMeshPartGenerator.AddSweptProfile(
            geometry,
            centerline,
            parts,
            track.MainPaletteIndex,
            track.AdditionalPaletteIndex,
            track.SupportPaletteIndex,
            palette,
            rollBegin,
            rollEnd,
            GetVertexBuilder?.Invoke(track, lod),
            lod,
            startTangent,
            endTangent,
            preferredSide,
            smoothRollTransition);
    }

    public float GetMaximumProfileProjection(in RctTrackElementData track, Vector3 direction, TrackCenterlineFrame frame, int lod)
    {
        var maximumProjection = float.NegativeInfinity;
        foreach (var shape in GetParts(track, lod)) {
            foreach (var point in shape.Vertices) {
                var offset = frame.Side * point.X + frame.Up * point.Y;
                maximumProjection = MathF.Max(maximumProjection, Vector3.Dot(offset, direction));
            }
        }

        return maximumProjection;
    }

    private TrackRailProfileShape[] GetParts(in RctTrackElementData track, int lod)
    {
        var cacheKey = (TrackType: track.Part, track.HasChainLift, lod);
        var trackData = track;
        return partsByTrackType.GetOrAdd(
            cacheKey,
            static (_, state) => state.GetRailParts(state.Track, state.Lod).ToArray(),
            (Track: trackData, Lod: lod, GetRailParts: getRailParts));
    }
}

internal static class TrackMeshPartGenerator
{
    public static void AddSweptProfile(
        TrackMeshGeometry geometry,
        ReadOnlySpan<Vector3> centerline,
        TrackRailProfileShape[] shapes,
        byte mainPaletteIndex,
        byte alternatePaletteIndex,
        byte supportPaletteIndex,
        ReadOnlySpan<RctPaletteEntry> palette,
        float rollBegin,
        float rollEnd,
        TrackPartVertexBuilder? buildVertex,
        int lod,
        Vector3? startTangent = null,
        Vector3? endTangent = null,
        Vector3? preferredSide = null,
        bool smoothRollTransition = false)
    {
        if (centerline.Length < 2) return;

        var distances = buildVertex is null ? null : TrackCenterlineGeometry.GetCumulativeDistances(centerline);

        foreach (var shape in shapes) {
            if (shape.Vertices.Length < 2) continue;

            var color = shape.Swatch switch {
                TrackRailSwatch.Main => GetPaletteColor(mainPaletteIndex, palette),
                TrackRailSwatch.Alternate => GetPaletteColor(alternatePaletteIndex, palette),
                TrackRailSwatch.Support => GetPaletteColor(supportPaletteIndex, palette),
                TrackRailSwatch.None => shape.Color,
                _ => throw new InvalidDataException($"Unknown rail swatch {shape.Swatch}.")
            };

            var edgeCount = shape.Closed ? shape.Vertices.Length : shape.Vertices.Length - 1;
            var stationVertices = new uint[centerline.Length, shape.Vertices.Length];
            var frames = geometry.GetFrames(centerline, rollBegin, rollEnd, startTangent, endTangent, preferredSide, smoothRollTransition);
            if (frames.Length != centerline.Length) return;

            for (var station = 0; station < centerline.Length; station++) {
                var normalSums = new Vector3[shape.Vertices.Length];
                var frame = frames[station];
                var tangent = frame.Tangent;
                var side = frame.Side;
                var up = frame.Up;
                var progress = distances is null ? 0.0f : TrackCenterlineGeometry.GetLocalProgress(distances[station], distances[^1]);

                for (var edge = 0; edge < edgeCount; edge++) {
                    var next = (edge + 1) % shape.Vertices.Length;
                    var a = shape.Vertices[edge];
                    var b = shape.Vertices[next];
                    var profileEdge = side * (b.X - a.X) + up * (b.Y - a.Y);
                    var faceNormal = Vector3.Cross(profileEdge, tangent);
                    if (faceNormal.LengthSquared() <= float.Epsilon) continue;

                    faceNormal = Vector3.Normalize(faceNormal);
                    normalSums[edge] += faceNormal;
                    normalSums[next] += faceNormal;
                }

                for (var vertex = 0; vertex < shape.Vertices.Length; vertex++) {
                    var point = shape.Vertices[vertex];
                    var normal = normalSums[vertex];
                    if (normal.LengthSquared() <= float.Epsilon)
                        normal = side;

                    var position = centerline[station] + side * point.X + up * point.Y;
                    if (buildVertex is not null) {
                        var localPosition = new Vector3(point, 0.0f);
                        var localNormal = new Vector3(Vector3.Dot(normal, side), Vector3.Dot(normal, up), Vector3.Dot(normal, tangent));
                        buildVertex(ref localPosition, ref localNormal, progress, lod);
                        position = centerline[station] + side * localPosition.X + up * localPosition.Y + tangent * localPosition.Z;
                        normal = side * localNormal.X + up * localNormal.Y + tangent * localNormal.Z;
                    }

                    stationVertices[station, vertex] = geometry.AddIndexedVertex(
                        position,
                        normal,
                        color,
                        shape.Specular);
                }
            }

            for (var station = 0; station < centerline.Length - 1; station++) {
                for (var edge = 0; edge < edgeCount; edge++) {
                    var next = (edge + 1) % shape.Vertices.Length;

                    geometry.AddIndexedTriangle(
                        stationVertices[station, edge],
                        stationVertices[station + 1, edge],
                        stationVertices[station + 1, next]);

                    geometry.AddIndexedTriangle(
                        stationVertices[station, edge],
                        stationVertices[station + 1, next],
                        stationVertices[station, next]);
                }
            }
        }
    }

    public static TrackCenterlineFrame[] CreateFrames(
        ReadOnlySpan<Vector3> centerline,
        float rollBegin,
        float rollEnd,
        Vector3? startTangent,
        Vector3? endTangent,
        Vector3? preferredSide,
        bool smoothRollTransition)
    {
        if (centerline.Length < 2) return [];

        var frames = new TrackCenterlineFrame[centerline.Length];
        for (var station = 0; station < centerline.Length; station++) {
            var previous = centerline[Math.Max(0, station - 1)];
            var next = centerline[Math.Min(centerline.Length - 1, station + 1)];
            var tangent = station == 0 && startTangent.HasValue
                ? startTangent.Value
                : station == centerline.Length - 1 && endTangent.HasValue
                    ? endTangent.Value
                    : next - previous;

            if (tangent.LengthSquared() <= float.Epsilon)
                tangent = station + 1 < centerline.Length ? next - centerline[station] : centerline[station] - previous;
            if (tangent.LengthSquared() <= float.Epsilon) return [];

            tangent = Vector3.Normalize(tangent);
            var side = preferredSide.HasValue
                ? preferredSide.Value - tangent * Vector3.Dot(preferredSide.Value, tangent)
                : Vector3.Cross(Vector3.UnitY, tangent);
            if (side.LengthSquared() <= float.Epsilon)
                side = Vector3.UnitX - tangent * Vector3.Dot(Vector3.UnitX, tangent);
            if (side.LengthSquared() <= float.Epsilon)
                side = Vector3.UnitZ - tangent * Vector3.Dot(Vector3.UnitZ, tangent);
            side = Vector3.Normalize(side);

            var up = Vector3.Normalize(Vector3.Cross(tangent, side));
            var rollProgress = station / (float)(centerline.Length - 1);
            if (smoothRollTransition)
                rollProgress = rollProgress * rollProgress * (3.0f - 2.0f * rollProgress);
            var roll = rollBegin + (rollEnd - rollBegin) * rollProgress;
            if (roll != 0.0f) {
                var rotation = Quaternion.CreateFromAxisAngle(tangent, roll);
                side = Vector3.Transform(side, rotation);
                up = Vector3.Transform(up, rotation);
            }

            frames[station] = new TrackCenterlineFrame(tangent, side, up);
        }

        return frames;
    }

    internal static TrackRgba8 GetPaletteColor(byte paletteIndex, ReadOnlySpan<RctPaletteEntry> palette)
    {
        if (paletteIndex >= palette.Length)
            throw new InvalidDataException($"Track palette index {paletteIndex} is outside the {palette.Length}-entry palette.");

        var entry = palette[paletteIndex];
        return new TrackRgba8(entry.Red, entry.Green, entry.Blue, entry.Alpha);
    }
}
