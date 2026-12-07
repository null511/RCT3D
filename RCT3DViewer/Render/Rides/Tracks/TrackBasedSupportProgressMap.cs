using RCT3D.Interop.Models;

namespace RCT3D.Render.Rides.Tracks;

internal static class TrackBasedSupportProgressMap
{
    private const float EighthTurnInsetProgress = 16.0f / 87.0f;

    private static readonly float[] defaultProgress = [0.5f];
    private static readonly float[] noProgress = [];
    private static readonly float[] firstEighthTurnProgress = [EighthTurnInsetProgress];
    private static readonly float[] lastEighthTurnProgress = [1.0f - EighthTurnInsetProgress];

    private static readonly IReadOnlyDictionary<RctTrackElementType, Func<RctTrackElementData, float[]>> mappings =
        new Dictionary<RctTrackElementType, Func<RctTrackElementData, float[]>> {
            [RctTrackElementType.Flat] = GetStraightProgress,
            [RctTrackElementType.DiagFlat] = GetStraightProgress,
            [RctTrackElementType.Down25] = GetStraightProgress,
            [RctTrackElementType.Up25] = GetStraightProgress,
            [RctTrackElementType.SBendLeft] = GetSBendProgress,
            [RctTrackElementType.SBendRight] = GetSBendProgress,
            [RctTrackElementType.SBendLeftCovered] = GetSBendProgress,
            [RctTrackElementType.SBendRightCovered] = GetSBendProgress,
            [RctTrackElementType.LeftEighthToDiag] = GetEighthTurnProgress,
            [RctTrackElementType.RightEighthToDiag] = GetEighthTurnProgress,
            [RctTrackElementType.LeftEighthToOrthogonal] = GetEighthTurnProgress,
            [RctTrackElementType.RightEighthToOrthogonal] = GetEighthTurnProgress,
            [RctTrackElementType.LeftEighthBankToDiag] = GetEighthTurnProgress,
            [RctTrackElementType.RightEighthBankToDiag] = GetEighthTurnProgress,
            [RctTrackElementType.LeftEighthBankToOrthogonal] = GetEighthTurnProgress,
            [RctTrackElementType.RightEighthBankToOrthogonal] = GetEighthTurnProgress,
        };

    public static float[] GetProgresses(in RctTrackElementData track) =>
        mappings.TryGetValue(track.Part, out var getProgresses)
            ? getProgresses(track)
            : defaultProgress;

    private static float[] GetStraightProgress(RctTrackElementData track) =>
        track.Sequence % 2 == 0 ? defaultProgress : noProgress;

    private static float[] GetSBendProgress(RctTrackElementData track) =>
        [(track.Sequence + 0.5f) / track.SequenceCount];

    private static float[] GetEighthTurnProgress(RctTrackElementData track)
    {
        if (track.Sequence == 0)
            return firstEighthTurnProgress;

        if (track.Sequence == track.SequenceCount - 1)
            return lastEighthTurnProgress;

        return noProgress;
    }
}
