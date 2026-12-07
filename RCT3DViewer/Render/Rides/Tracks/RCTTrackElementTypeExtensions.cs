using RCT3D.Interop.Models;

namespace RCT3D.Render.Rides.Tracks;

internal static class RCTTrackElementTypeExtensions
{
    extension(RctTrackElementType elementType)
    {
        public bool IsStationPlatform() => elementType is
            RctTrackElementType.BeginStation or RctTrackElementType.MiddleStation or RctTrackElementType.EndStation;

        public bool IsLoop() => elementType is
            RctTrackElementType.HalfLoopDown or RctTrackElementType.HalfLoopUp or
            RctTrackElementType.LeftVerticalLoop or RctTrackElementType.RightVerticalLoop or
            RctTrackElementType.LeftMediumHalfLoopDown or RctTrackElementType.RightMediumHalfLoopDown or
            RctTrackElementType.LeftMediumHalfLoopUp or RctTrackElementType.RightMediumHalfLoopUp or
            RctTrackElementType.LeftLargeHalfLoopDown or RctTrackElementType.RightLargeHalfLoopDown or
            RctTrackElementType.LeftLargeHalfLoopUp or RctTrackElementType.RightLargeHalfLoopUp;

        public bool IsEighthTurn() => elementType is
            RctTrackElementType.LeftEighthToDiag or RctTrackElementType.RightEighthToDiag
            or RctTrackElementType.LeftEighthToOrthogonal or RctTrackElementType.RightEighthToOrthogonal
            or RctTrackElementType.LeftEighthBankToDiag or RctTrackElementType.RightEighthBankToDiag
            or RctTrackElementType.LeftEighthBankToOrthogonal or RctTrackElementType.RightEighthBankToOrthogonal;

        public bool IsDiagonal() => elementType is
            RctTrackElementType.DiagFlat or RctTrackElementType.DiagUp25 or RctTrackElementType.DiagDown25
            or RctTrackElementType.DiagFlatToUp25 or RctTrackElementType.DiagUp25ToFlat
            or RctTrackElementType.DiagFlatToDown25 or RctTrackElementType.DiagDown25ToFlat;

        public bool HasIncline() => elementType is
            RctTrackElementType.FlatToUp25 or RctTrackElementType.Up25ToFlat or
            RctTrackElementType.FlatToDown25 or RctTrackElementType.Down25ToFlat or
            RctTrackElementType.Up25 or RctTrackElementType.Down25 or
            RctTrackElementType.Up25ToUp60 or RctTrackElementType.Up60ToUp25 or
            RctTrackElementType.Up60 or RctTrackElementType.Down60 or
            RctTrackElementType.PoweredLift;

        public bool IsCovered() => elementType is
            RctTrackElementType.FlatCovered or
            RctTrackElementType.FlatToUp25Covered or
            RctTrackElementType.FlatToDown25Covered or
            RctTrackElementType.LeftQuarterTurn5TilesCovered or
            RctTrackElementType.RightQuarterTurn5TilesCovered or
            RctTrackElementType.LeftQuarterTurn3TilesCovered or
            RctTrackElementType.RightQuarterTurn3TilesCovered or
            RctTrackElementType.SBendLeftCovered or
            RctTrackElementType.SBendRightCovered or
            RctTrackElementType.Up25Covered or
            RctTrackElementType.Up25ToFlatCovered or
            RctTrackElementType.Up25ToUp60Covered or
            RctTrackElementType.Up60Covered or
            RctTrackElementType.Up60ToUp25Covered or
            RctTrackElementType.Down25Covered or
            RctTrackElementType.Down60Covered or
            RctTrackElementType.Down25ToDown60Covered or
            RctTrackElementType.Down60ToDown25Covered or
            RctTrackElementType.Down25ToFlatCovered;
    }

    //public static bool IsLift(this RCTTrackElementType elementType) => elementType is
    //    RCTTrackElementType.flattoup25
}
