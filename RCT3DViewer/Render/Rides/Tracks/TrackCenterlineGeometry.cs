using RCT3D.Interop.Models;
using System.Numerics;

namespace RCT3D.Render.Rides.Tracks;

internal static class TrackCenterlineGeometry
{
    public const int CurveSubdivisionsPerTile = 8;
    public const float VerticalInvertedAnchorOffset = 0.0f;


    public static Vector3 GetDirection(byte direction) => direction switch {
        0 => -Vector3.UnitX,
        1 => Vector3.UnitZ,
        2 => Vector3.UnitX,
        3 => -Vector3.UnitZ,
        _ => throw new InvalidDataException($"OpenRCT2 returned invalid track direction {direction}.")
    };

    public static byte CombineDirection(byte direction, sbyte rotation) =>
        (byte)(((direction + rotation) & 3) | (rotation & 4));

    public static Vector3 GetTrackDirection(byte direction) => direction switch {
        0 => -Vector3.UnitX,
        1 => Vector3.UnitZ,
        2 => Vector3.UnitX,
        3 => -Vector3.UnitZ,
        4 => Vector3.Normalize(new Vector3(-1.0f, 0.0f, 1.0f)),
        5 => Vector3.Normalize(new Vector3(1.0f, 0.0f, 1.0f)),
        6 => Vector3.Normalize(new Vector3(1.0f, 0.0f, -1.0f)),
        7 => Vector3.Normalize(new Vector3(-1.0f, 0.0f, -1.0f)),
        _ => throw new InvalidDataException($"OpenRCT2 returned invalid track direction {direction}.")
    };

    public static Vector3 GetTrackLeftDirection(Vector3 tangent, byte fallbackDirection)
    {
        var horizontalTangent = new Vector3(tangent.X, 0.0f, tangent.Z);
        if (horizontalTangent.LengthSquared() <= float.Epsilon)
            horizontalTangent = GetTrackDirection(fallbackDirection);

        return Vector3.Normalize(Vector3.Cross(Vector3.Normalize(horizontalTangent), Vector3.UnitY));
    }

    public static int GetHorizontalTurnDirection(ReadOnlySpan<Vector3> points, float progress)
    {
        if (points.Length < 3 || !float.IsFinite(progress) || progress < 0.0f || progress > 1.0f)
            return 0;

        var totalLength = 0.0f;
        for (var i = 0; i < points.Length - 1; i++)
            totalLength += Vector3.Distance(points[i], points[i + 1]);

        if (totalLength <= float.Epsilon)
            return 0;

        var targetDistance = totalLength * progress;
        var traversedDistance = 0.0f;
        var segmentIndex = -1;
        for (var i = 0; i < points.Length - 1; i++) {
            var segmentLength = Vector3.Distance(points[i], points[i + 1]);
            if (segmentLength <= float.Epsilon) continue;

            if (targetDistance <= traversedDistance + segmentLength || i == points.Length - 2) {
                segmentIndex = i;
                break;
            }

            traversedDistance += segmentLength;
        }

        if (segmentIndex < 0)
            return 0;

        var beforeIndex = Math.Max(0, segmentIndex - 1);
        var afterIndex = Math.Min(points.Length - 2, segmentIndex + 1);
        var before = points[beforeIndex + 1] - points[beforeIndex];
        var after = points[afterIndex + 1] - points[afterIndex];
        before.Y = 0.0f;
        after.Y = 0.0f;
        if (before.LengthSquared() <= float.Epsilon || after.LengthSquared() <= float.Epsilon)
            return 0;

        before = Vector3.Normalize(before);
        after = Vector3.Normalize(after);
        var signedTurn = before.X * after.Z - before.Z * after.X;
        return MathF.Abs(signedTurn) <= 1e-5f ? 0 : Math.Sign(signedTurn);
    }

    public static Vector3 GetTileCenter(in RctTrackElementData track) =>
        new((track.TileX + 0.5f) * WorldUnits.TileSize, 0.0f, (track.TileY + 0.5f) * WorldUnits.TileSize);

    public static float[] GetCumulativeDistances(ReadOnlySpan<Vector3> centerline)
    {
        var distances = new float[centerline.Length];
        for (var i = 1; i < centerline.Length; i++)
            distances[i] = distances[i - 1] + Vector3.Distance(centerline[i - 1], centerline[i]);

        return distances;
    }

    public static float GetLocalProgress(float distance, float length)
    {
        if (!float.IsFinite(distance) || !float.IsFinite(length))
            throw new InvalidDataException("Track shape progress requires finite centerline distances.");

        // A collapsed path has no longitudinal extent. Brace vertices can overhang either end.
        return length > 0.0f ? Math.Clamp(distance / length, 0.0f, 1.0f) : 0.0f;
    }

    public static float GetPitchSlope(RctTrackElementType pieceType, bool atStart)
    {
        if (pieceType is RctTrackElementType.LeftZeroGRollUp
            or RctTrackElementType.RightZeroGRollUp)
            return atStart ? Pitch.Slope25 : Pitch.None;

        if (pieceType is RctTrackElementType.LeftZeroGRollDown
            or RctTrackElementType.RightZeroGRollDown)
            return atStart ? Pitch.None : -Pitch.Slope25;

        if (pieceType is RctTrackElementType.LeftLargeZeroGRollUp
            or RctTrackElementType.RightLargeZeroGRollUp)
            return atStart ? Pitch.Slope60 : Pitch.None;

        if (pieceType is RctTrackElementType.LeftLargeZeroGRollDown
            or RctTrackElementType.RightLargeZeroGRollDown)
            return atStart ? Pitch.None : -Pitch.Slope60;

        if (pieceType is RctTrackElementType.LeftQuarterTurn1TileUp60
            or RctTrackElementType.RightQuarterTurn1TileUp60)
            return Pitch.Slope60;

        if (pieceType is RctTrackElementType.LeftQuarterTurn1TileDown60
            or RctTrackElementType.RightQuarterTurn1TileDown60)
            return -Pitch.Slope60;

        if (pieceType is RctTrackElementType.LeftQuarterTurn3TilesUp25
            or RctTrackElementType.RightQuarterTurn3TilesUp25
            or RctTrackElementType.LeftQuarterTurn5TilesUp25
            or RctTrackElementType.RightQuarterTurn5TilesUp25
            or RctTrackElementType.LeftBankedQuarterTurn3TileUp25
            or RctTrackElementType.RightBankedQuarterTurn3TileUp25
            or RctTrackElementType.LeftBankedQuarterTurn5TileUp25
            or RctTrackElementType.RightBankedQuarterTurn5TileUp25)
            return Pitch.Slope25;

        if (pieceType is RctTrackElementType.LeftQuarterTurn3TilesDown25
            or RctTrackElementType.RightQuarterTurn3TilesDown25
            or RctTrackElementType.LeftQuarterTurn5TilesDown25
            or RctTrackElementType.RightQuarterTurn5TilesDown25
            or RctTrackElementType.LeftBankedQuarterTurn3TileDown25
            or RctTrackElementType.RightBankedQuarterTurn3TileDown25
            or RctTrackElementType.LeftBankedQuarterTurn5TileDown25
            or RctTrackElementType.RightBankedQuarterTurn5TileDown25)
            return -Pitch.Slope25;

        if (pieceType is RctTrackElementType.Up25LeftBanked
            or RctTrackElementType.Up25RightBanked
            or RctTrackElementType.Up25ToLeftBankedUp25
            or RctTrackElementType.Up25ToRightBankedUp25
            or RctTrackElementType.LeftBankedUp25ToUp25
            or RctTrackElementType.RightBankedUp25ToUp25
            or RctTrackElementType.LeftEighthToDiagUp25
            or RctTrackElementType.RightEighthToDiagUp25
            or RctTrackElementType.LeftEighthToOrthogonalUp25
            or RctTrackElementType.RightEighthToOrthogonalUp25
            or RctTrackElementType.LeftEighthBankToDiagUp25
            or RctTrackElementType.RightEighthBankToDiagUp25
            or RctTrackElementType.LeftEighthBankToOrthogonalUp25
            or RctTrackElementType.RightEighthBankToOrthogonalUp25)
            return Pitch.Slope25;

        if (pieceType is RctTrackElementType.Down25LeftBanked
            or RctTrackElementType.Down25RightBanked
            or RctTrackElementType.Down25ToLeftBankedDown25
            or RctTrackElementType.Down25ToRightBankedDown25
            or RctTrackElementType.LeftBankedDown25ToDown25
            or RctTrackElementType.RightBankedDown25ToDown25
            or RctTrackElementType.LeftEighthToDiagDown25
            or RctTrackElementType.RightEighthToDiagDown25
            or RctTrackElementType.LeftEighthToOrthogonalDown25
            or RctTrackElementType.RightEighthToOrthogonalDown25
            or RctTrackElementType.LeftEighthBankToDiagDown25
            or RctTrackElementType.RightEighthBankToDiagDown25
            or RctTrackElementType.LeftEighthBankToOrthogonalDown25
            or RctTrackElementType.RightEighthBankToOrthogonalDown25)
            return -Pitch.Slope25;

        var isUpTransition = pieceType is RctTrackElementType.LeftBankToUp25
            or RctTrackElementType.RightBankToUp25
            or RctTrackElementType.LeftBankToLeftQuarterTurn3TilesUp25
            or RctTrackElementType.RightBankToRightQuarterTurn3TilesUp25
            or RctTrackElementType.Up25ToLeftBank
            or RctTrackElementType.Up25ToRightBank
            or RctTrackElementType.DiagLeftBankToUp25
            or RctTrackElementType.DiagRightBankToUp25
            or RctTrackElementType.DiagUp25ToLeftBank
            or RctTrackElementType.DiagUp25ToRightBank
            or RctTrackElementType.LeftBankedFlatToLeftBankedUp25
            or RctTrackElementType.RightBankedFlatToRightBankedUp25
            or RctTrackElementType.LeftBankedUp25ToLeftBankedFlat
            or RctTrackElementType.RightBankedUp25ToRightBankedFlat
            or RctTrackElementType.LeftBankedUp25ToFlat
            or RctTrackElementType.RightBankedUp25ToFlat
            or RctTrackElementType.FlatToLeftBankedUp25
            or RctTrackElementType.FlatToRightBankedUp25;

        var isDownTransition = pieceType is RctTrackElementType.LeftBankToDown25
            or RctTrackElementType.RightBankToDown25
            or RctTrackElementType.Down25ToLeftBank
            or RctTrackElementType.Down25ToRightBank
            or RctTrackElementType.DiagLeftBankToDown25
            or RctTrackElementType.DiagRightBankToDown25
            or RctTrackElementType.DiagDown25ToLeftBank
            or RctTrackElementType.DiagDown25ToRightBank
            or RctTrackElementType.LeftBankedFlatToLeftBankedDown25
            or RctTrackElementType.RightBankedFlatToRightBankedDown25
            or RctTrackElementType.LeftBankedDown25ToLeftBankedFlat
            or RctTrackElementType.RightBankedDown25ToRightBankedFlat
            or RctTrackElementType.LeftBankedDown25ToFlat
            or RctTrackElementType.RightBankedDown25ToFlat
            or RctTrackElementType.FlatToLeftBankedDown25
            or RctTrackElementType.FlatToRightBankedDown25;

        if (!isUpTransition && !isDownTransition) return Pitch.None;

        var isSlopeAtStart = pieceType is RctTrackElementType.Up25ToLeftBank
            or RctTrackElementType.Up25ToRightBank
            or RctTrackElementType.DiagUp25ToLeftBank
            or RctTrackElementType.DiagUp25ToRightBank
            or RctTrackElementType.Down25ToLeftBank
            or RctTrackElementType.Down25ToRightBank
            or RctTrackElementType.LeftBankedUp25ToLeftBankedFlat
            or RctTrackElementType.RightBankedUp25ToRightBankedFlat
            or RctTrackElementType.LeftBankedUp25ToFlat
            or RctTrackElementType.RightBankedUp25ToFlat
            or RctTrackElementType.LeftBankedDown25ToLeftBankedFlat
            or RctTrackElementType.RightBankedDown25ToRightBankedFlat
            or RctTrackElementType.LeftBankedDown25ToFlat
            or RctTrackElementType.RightBankedDown25ToFlat
            or RctTrackElementType.DiagDown25ToLeftBank
            or RctTrackElementType.DiagDown25ToRightBank;

        if (atStart != isSlopeAtStart) return Pitch.None;

        return isUpTransition ? Pitch.Slope25 : -Pitch.Slope25;
    }

    public static (float Start, float End)? GetDiagonalSlopeTransitionPitches(RctTrackElementType pieceType) => pieceType switch {
        RctTrackElementType.DiagLeftBankToUp25 or RctTrackElementType.DiagRightBankToUp25
            => (Pitch.None, Pitch.Slope25),
        RctTrackElementType.DiagUp25ToLeftBank or RctTrackElementType.DiagUp25ToRightBank
            => (Pitch.Slope25, Pitch.None),
        RctTrackElementType.DiagLeftBankToDown25 or RctTrackElementType.DiagRightBankToDown25
            => (Pitch.None, -Pitch.Slope25),
        RctTrackElementType.DiagDown25ToLeftBank or RctTrackElementType.DiagDown25ToRightBank
            => (-Pitch.Slope25, Pitch.None),
        RctTrackElementType.DiagFlatToUp25 => (Pitch.None, Pitch.Slope25),
        RctTrackElementType.DiagUp25ToFlat => (Pitch.Slope25, Pitch.None),
        RctTrackElementType.DiagFlatToDown25 => (Pitch.None, -Pitch.Slope25),
        RctTrackElementType.DiagDown25ToFlat => (-Pitch.Slope25, Pitch.None),
        RctTrackElementType.DiagFlatToUp60 => (Pitch.None, Pitch.Slope60),
        RctTrackElementType.DiagUp60ToFlat => (Pitch.Slope60, Pitch.None),
        RctTrackElementType.DiagFlatToDown60 => (Pitch.None, -Pitch.Slope60),
        RctTrackElementType.DiagDown60ToFlat => (-Pitch.Slope60, Pitch.None),
        RctTrackElementType.DiagUp25ToUp60 => (Pitch.Slope25, Pitch.Slope60),
        RctTrackElementType.DiagUp60ToUp25 => (Pitch.Slope60, Pitch.Slope25),
        RctTrackElementType.DiagDown25ToDown60 => (-Pitch.Slope25, -Pitch.Slope60),
        RctTrackElementType.DiagDown60ToDown25 => (-Pitch.Slope60, -Pitch.Slope25),
        RctTrackElementType.DiagUp25ToLeftBankedUp25 or RctTrackElementType.DiagUp25ToRightBankedUp25
            or RctTrackElementType.DiagLeftBankedUp25ToUp25 or RctTrackElementType.DiagRightBankedUp25ToUp25
            or RctTrackElementType.DiagUp25LeftBanked or RctTrackElementType.DiagUp25RightBanked
            => (Pitch.Slope25, Pitch.Slope25),
        RctTrackElementType.DiagDown25ToLeftBankedDown25 or RctTrackElementType.DiagDown25ToRightBankedDown25
            or RctTrackElementType.DiagLeftBankedDown25ToDown25 or RctTrackElementType.DiagRightBankedDown25ToDown25
            or RctTrackElementType.DiagDown25LeftBanked or RctTrackElementType.DiagDown25RightBanked
            => (-Pitch.Slope25, -Pitch.Slope25),
        RctTrackElementType.DiagLeftBankedFlatToLeftBankedUp25 or RctTrackElementType.DiagRightBankedFlatToRightBankedUp25
            or RctTrackElementType.DiagFlatToLeftBankedUp25 or RctTrackElementType.DiagFlatToRightBankedUp25
            => (Pitch.None, Pitch.Slope25),
        RctTrackElementType.DiagLeftBankedUp25ToLeftBankedFlat or RctTrackElementType.DiagRightBankedUp25ToRightBankedFlat
            or RctTrackElementType.DiagLeftBankedUp25ToFlat or RctTrackElementType.DiagRightBankedUp25ToFlat
            => (Pitch.Slope25, Pitch.None),
        RctTrackElementType.DiagLeftBankedFlatToLeftBankedDown25 or RctTrackElementType.DiagRightBankedFlatToRightBankedDown25
            or RctTrackElementType.DiagFlatToLeftBankedDown25 or RctTrackElementType.DiagFlatToRightBankedDown25
            => (Pitch.None, -Pitch.Slope25),
        RctTrackElementType.DiagLeftBankedDown25ToLeftBankedFlat or RctTrackElementType.DiagRightBankedDown25ToRightBankedFlat
            or RctTrackElementType.DiagLeftBankedDown25ToFlat or RctTrackElementType.DiagRightBankedDown25ToFlat
            => (-Pitch.Slope25, Pitch.None),
        RctTrackElementType.DiagFlatToUp60LongBase => (Pitch.None, Pitch.Slope60),
        RctTrackElementType.DiagUp60ToFlatLongBase => (Pitch.Slope60, Pitch.None),
        RctTrackElementType.DiagFlatToDown60LongBase => (Pitch.None, -Pitch.Slope60),
        RctTrackElementType.DiagDown60ToFlatLongBase => (-Pitch.Slope60, Pitch.None),
        _ => null,
    };

    public static Vector3[] CreateCubicCurvePoints(
        Vector3 start,
        Vector3 end,
        Vector3 startDirection,
        Vector3 endDirection,
        float controlLength,
        int subdivisions) =>
        CreateCubicCurvePoints(start, end, startDirection, endDirection, controlLength, controlLength, subdivisions);

    public static Vector3[] CreateCubicCurvePoints(
        Vector3 start,
        Vector3 end,
        Vector3 startDirection,
        Vector3 endDirection,
        float startControlLength,
        float endControlLength,
        int subdivisions)
    {
        var control1 = start + startDirection * startControlLength;
        var control2 = end - endDirection * endControlLength;
        var points = new Vector3[subdivisions + 1];

        for (var i = 0; i <= subdivisions; i++) {
            var t = i / (float)subdivisions;
            var inverseT = 1.0f - t;
            points[i] = inverseT * inverseT * inverseT * start
                + 3.0f * inverseT * inverseT * t * control1
                + 3.0f * inverseT * t * t * control2
                + t * t * t * end;
        }

        return points;
    }

    public static Vector3[] CreateLoopCurvePoints(
        Vector3 start,
        Vector3 end,
        Vector3 startDirection,
        Vector3 endDirection,
        float startControlLength,
        float endControlLength,
        int subdivisions,
        TrackMeshGeometry geometry,
        Vector3 preferredSide)
    {
        if (geometry.CenterlineVerticalOffset == 0.0f)
            return CreateCubicCurvePoints(start, end, startDirection, endDirection,
                startControlLength, endControlLength, subdivisions);

        var control1 = start + startDirection * startControlLength;
        var control2 = end - endDirection * endControlLength;
        var forward = Vector3.Normalize(Vector3.Cross(preferredSide, Vector3.UnitY));
        var firstDelta = control1 - start;
        var middleDelta = control2 - control1;
        var lastDelta = end - control2;
        var a = Vector3.Dot(firstDelta - 2.0f * middleDelta + lastDelta, forward);
        var b = Vector3.Dot(2.0f * (middleDelta - firstDelta), forward);
        var c = Vector3.Dot(firstDelta, forward);
        var roots = new List<float>(2);
        const float epsilon = 1e-5f;
        if (MathF.Abs(a) <= epsilon) {
            if (MathF.Abs(b) > epsilon)
                AddRoot(-c / b);
        }
        else {
            var discriminant = b * b - 4.0f * a * c;
            if (discriminant >= 0.0f) {
                var squareRoot = MathF.Sqrt(discriminant);
                AddRoot((-b - squareRoot) / (2.0f * a));
                AddRoot((-b + squareRoot) / (2.0f * a));
            }
        }
        roots.Sort();

        var points = new List<Vector3>(subdivisions + roots.Count + 1) { start };
        var segmentStart = start;
        var segmentControl1 = control1;
        var segmentControl2 = control2;
        var segmentStartOffset = Vector3.Zero;
        var previousT = 0.0f;
        foreach (var t in roots) {
            var localT = (t - previousT) / (1.0f - previousT);
            var p01 = Vector3.Lerp(segmentStart, segmentControl1, localT);
            var p12 = Vector3.Lerp(segmentControl1, segmentControl2, localT);
            var p23 = Vector3.Lerp(segmentControl2, end, localT);
            var p012 = Vector3.Lerp(p01, p12, localT);
            var p123 = Vector3.Lerp(p12, p23, localT);
            var anchor = Vector3.Lerp(p012, p123, localT);
            // Locate vertical anchors in the loop's side profile, retaining lateral interpolation.
            var tangent = p123 - p012;
            var up = Vector3.Cross(tangent, preferredSide);
            if (up.LengthSquared() <= float.Epsilon)
                throw new InvalidDataException("Loop vertical anchor has no valid profile-up direction.");
            var anchorOffset = Vector3.Normalize(up) * geometry.CenterlineVerticalOffset;
            AppendSegment(segmentStart + segmentStartOffset, p01 + segmentStartOffset,
                p012 + anchorOffset, anchor + anchorOffset, t - previousT);
            segmentStart = anchor;
            segmentControl1 = p123;
            segmentControl2 = p23;
            segmentStartOffset = anchorOffset;
            previousT = t;
        }
        AppendSegment(segmentStart + segmentStartOffset, segmentControl1 + segmentStartOffset,
            segmentControl2, end, 1.0f - previousT);
        return points.ToArray();

        void AddRoot(float t)
        {
            if (t > epsilon && t < 1.0f - epsilon
                && !roots.Any(existing => MathF.Abs(existing - t) <= epsilon))
                roots.Add(t);
        }

        void AppendSegment(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float duration)
        {
            var count = Math.Max(1, (int)MathF.Ceiling(subdivisions * duration));
            for (var i = 1; i <= count; i++) {
                var t = i / (float)count;
                var p01 = Vector3.Lerp(p0, p1, t);
                var p12 = Vector3.Lerp(p1, p2, t);
                var p23 = Vector3.Lerp(p2, p3, t);
                points.Add(Vector3.Lerp(Vector3.Lerp(p01, p12, t), Vector3.Lerp(p12, p23, t), t));
            }
        }
    }

    public static Vector3[] CreateSemicirclePoints(
        Vector3 start,
        Vector3 end,
        Vector3 startDirection,
        Vector3 endDirection,
        bool turnLeft,
        int subdivisions)
    {
        var chord = new Vector2(end.X - start.X, end.Z - start.Z);
        var radius = chord.Length() * 0.5f;
        if (radius <= float.Epsilon) return CreateCubicCurvePoints(start, end, startDirection, endDirection, 0.0f, subdivisions);

        var center = new Vector2((start.X + end.X) * 0.5f, (start.Z + end.Z) * 0.5f);
        var startOffset = new Vector2(start.X - center.X, start.Z - center.Y);
        var startAngle = MathF.Atan2(startOffset.Y, startOffset.X);
        var leftAngleDelta = turnLeft ? MathF.PI : -MathF.PI;
        var rightAngleDelta = -leftAngleDelta;
        var leftStartTangent = new Vector3(-MathF.Sin(startAngle) * leftAngleDelta, 0.0f, MathF.Cos(startAngle) * leftAngleDelta);
        var rightStartTangent = new Vector3(-MathF.Sin(startAngle) * rightAngleDelta, 0.0f, MathF.Cos(startAngle) * rightAngleDelta);
        var endAngle = startAngle + leftAngleDelta;
        var leftEndTangent = new Vector3(-MathF.Sin(endAngle) * leftAngleDelta, 0.0f, MathF.Cos(endAngle) * leftAngleDelta);
        endAngle = startAngle + rightAngleDelta;
        var rightEndTangent = new Vector3(-MathF.Sin(endAngle) * rightAngleDelta, 0.0f, MathF.Cos(endAngle) * rightAngleDelta);
        var leftScore = Vector3.Dot(leftStartTangent, startDirection) + Vector3.Dot(leftEndTangent, endDirection);
        var rightScore = Vector3.Dot(rightStartTangent, startDirection) + Vector3.Dot(rightEndTangent, endDirection);
        var angleDelta = leftScore >= rightScore ? leftAngleDelta : rightAngleDelta;
        var points = new Vector3[subdivisions + 1];

        for (var i = 0; i <= subdivisions; i++) {
            var t = i / (float)subdivisions;
            var angle = startAngle + angleDelta * t;
            points[i] = new Vector3(
                center.X + MathF.Cos(angle) * radius,
                start.Y + (end.Y - start.Y) * t,
                center.Y + MathF.Sin(angle) * radius);
        }

        points[0] = start;
        points[^1] = end;

        return points;
    }

    public static float GetRollRadians(sbyte roll, float bankAngleDegrees) => roll switch {
        0 => 0.0f,
        > 0 => bankAngleDegrees * (MathF.PI / 180.0f),
        < 0 => -bankAngleDegrees * (MathF.PI / 180.0f),
    };

    public static void AddVerticallyAlignedParts(in RctTrackElementData track,
        TrackMeshGeometry geometry,
        ReadOnlySpan<Vector3> centerline,
        IReadOnlyList<ITrackPartGenerator> partGenerators,
        ReadOnlySpan<RctPaletteEntry> paletteEntries,
        int lod,
        bool startVertical,
        bool endVertical,
        float rollBegin = 0.0f,
        float rollEnd = 0.0f,
        Vector3? startTangent = null,
        Vector3? endTangent = null,
        Vector3? preferredSide = null,
        bool smoothRollTransition = false)
    {
        var frames = TrackMeshPartGenerator.CreateFrames(
            centerline, rollBegin, rollEnd, startTangent, endTangent, preferredSide, smoothRollTransition);
        if (frames.Length != centerline.Length) return;

        var points = centerline.ToArray();
        var startOffset = startVertical ? GetVerticalProfileOffset(geometry, frames[0]) : Vector3.Zero;
        var endOffset = endVertical ? GetVerticalProfileOffset(geometry, frames[^1]) : Vector3.Zero;
        var followsVerticalWall = startVertical && endVertical
            && Vector3.Dot(frames[0].Tangent, frames[^1].Tangent) > 0.999f;
        for (var i = 0; i < points.Length; i++) {
            var amount = i / (float)(points.Length - 1);
            amount = amount * amount * (3.0f - 2.0f * amount);
            points[i] += followsVerticalWall
                ? GetVerticalProfileOffset(geometry, frames[i])
                : Vector3.Lerp(startOffset, endOffset, amount);
        }

        geometry.SetReferenceFrames(frames);

        try {
            AddParts(track, geometry, points, partGenerators, paletteEntries, lod,
                rollBegin, rollEnd, startTangent, endTangent, preferredSide, smoothRollTransition);
        }
        finally {
            geometry.SetReferenceFrames(null);
        }
    }

    public static Vector3 GetVerticalProfileOffset(
        TrackMeshGeometry geometry,
        TrackCenterlineFrame frame)
    {
        return frame.Up * geometry.CenterlineVerticalOffset;
    }

    public static void AddParts(in RctTrackElementData track, TrackMeshGeometry geometry, ReadOnlySpan<Vector3> centerline, IReadOnlyList<ITrackPartGenerator> partGenerators, ReadOnlySpan<RctPaletteEntry> paletteEntries, int lod, float rollBegin = 0.0f, float rollEnd = 0.0f, Vector3? startTangent = null, Vector3? endTangent = null, Vector3? preferredSide = null, bool smoothRollTransition = false)
    {
        geometry.CaptureCenterline(
            in track, centerline, rollBegin, rollEnd, startTangent, endTangent, preferredSide, smoothRollTransition);

        foreach (var partGenerator in partGenerators)
            partGenerator.Add(in track, geometry, centerline, paletteEntries, rollBegin, rollEnd, startTangent, endTangent, preferredSide, smoothRollTransition, lod);
    }
}

internal readonly record struct TrackCenterlinePath(byte Sequence, Vector3[] Points, TrackCenterlineFrame[] Frames);

internal readonly record struct TrackCenterlineFrame(Vector3 Tangent, Vector3 Side, Vector3 Up)
{
    public Matrix4x4 ToRotation() => new(
        Side.X, Side.Y, Side.Z, 0.0f,
        Up.X, Up.Y, Up.Z, 0.0f,
        Tangent.X, Tangent.Y, Tangent.Z, 0.0f,
        0.0f, 0.0f, 0.0f, 1.0f);
}
