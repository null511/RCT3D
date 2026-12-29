using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Tracks;

internal sealed class TrackPieceBuilderCatalog
{
    private readonly Dictionary<RctTrackElementType, ITrackPieceMeshBuilder> builders = new();

    public static TrackPieceBuilderCatalog Shared { get; } = Create();

    public IEnumerable<ITrackPieceMeshBuilder> Builders => builders.Values;

    public bool TryResolve(RctTrackElementType type, out ITrackPieceMeshBuilder builder) => builders.TryGetValue(type, out builder!);

    private static TrackPieceBuilderCatalog Create()
    {
        var catalog = new TrackPieceBuilderCatalog();

        catalog.RegisterMany(type => new StraightTrackPieceBuilder(type),
            RctTrackElementType.BeginStation,
            RctTrackElementType.BlockBrakes,
            RctTrackElementType.Booster,
            RctTrackElementType.Brakes,
            RctTrackElementType.DiagBooster,
            RctTrackElementType.Down25Brakes,
            RctTrackElementType.EndStation,
            RctTrackElementType.Flat,
            RctTrackElementType.FlatCovered,
            RctTrackElementType.LeftBank,
            RctTrackElementType.MiddleStation,
            RctTrackElementType.OnRidePhoto,
            RctTrackElementType.Rapids,
            RctTrackElementType.RightBank,
            RctTrackElementType.Waterfall,
            RctTrackElementType.Whirlpool);

        // Match the swept water edges at every track LOD.
        catalog.Register(new StraightTrackPieceBuilder(RctTrackElementType.LogFlumeReverser) { Subdivisions = 16 });
        catalog.Register(new WaterSplashTrackPieceBuilder());

        // Special pieces are registered in dedicated sections below.

        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Up25, Pitch.Slope25, Pitch.Slope25));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.PoweredLift, Pitch.Slope25, Pitch.Slope25));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Up60, Pitch.Slope60, Pitch.Slope60));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.FlatToUp25, Pitch.None, Pitch.Slope25));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Up25ToFlat, Pitch.Slope25, Pitch.None));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Up25ToUp60, Pitch.Slope25, Pitch.Slope60));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Up60ToUp25, Pitch.Slope60, Pitch.Slope25));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Down25, -Pitch.Slope25, -Pitch.Slope25));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Down60, -Pitch.Slope60, -Pitch.Slope60));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.FlatToDown25, Pitch.None, -Pitch.Slope25));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Down25ToFlat, -Pitch.Slope25, Pitch.None));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Down25ToDown60, -Pitch.Slope25, -Pitch.Slope60));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Down60ToDown25, -Pitch.Slope60, -Pitch.Slope25));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.FlatToUp60, Pitch.None, Pitch.Slope60));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Up60ToFlat, Pitch.Slope60, Pitch.None));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.FlatToDown60, Pitch.None, -Pitch.Slope60));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Down60ToFlat, -Pitch.Slope60, Pitch.None));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.BrakeForDrop, Pitch.None, -Pitch.Slope60));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Up25Covered, Pitch.Slope25, Pitch.Slope25));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Up60Covered, Pitch.Slope60, Pitch.Slope60));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.FlatToUp25Covered, Pitch.None, Pitch.Slope25));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Up25ToUp60Covered, Pitch.Slope25, Pitch.Slope60));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Up60ToUp25Covered, Pitch.Slope60, Pitch.Slope25));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Up25ToFlatCovered, Pitch.Slope25, Pitch.None));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Down25Covered, -Pitch.Slope25, -Pitch.Slope25));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Down60Covered, -Pitch.Slope60, -Pitch.Slope60));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.FlatToDown25Covered, Pitch.None, -Pitch.Slope25));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Down25ToDown60Covered, -Pitch.Slope25, -Pitch.Slope60));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Down60ToDown25Covered, -Pitch.Slope60, -Pitch.Slope25));
        catalog.Register(new SlopeTrackPieceBuilder(RctTrackElementType.Down25ToFlatCovered, -Pitch.Slope25, Pitch.None));

        catalog.RegisterMany(type => new VerticalTrackPieceBuilder(type),
            RctTrackElementType.Up90,
            RctTrackElementType.Down90,
            RctTrackElementType.Up60ToUp90,
            RctTrackElementType.Down60ToDown90,
            RctTrackElementType.Up90ToUp60,
            RctTrackElementType.Down90ToDown60,
            RctTrackElementType.ReverseFreefallVertical,
            RctTrackElementType.AirThrustVerticalDown);

        catalog.RegisterMany(type => new VerticalSlopeTrackPieceBuilder(type),
            RctTrackElementType.ReverseFreefallSlope,
            RctTrackElementType.AirThrustVerticalDownToLevel);
        catalog.Register(new AirThrustTopCapTrackPieceBuilder());

        catalog.RegisterMany(type => new LongBaseSlopeTrackPieceBuilder(type, Pitch.None, Pitch.Slope60),
            RctTrackElementType.FlatToUp60LongBase);
        catalog.Register(new LongBaseSlopeTrackPieceBuilder(RctTrackElementType.Up60ToFlatLongBase, Pitch.Slope60, Pitch.None));
        catalog.Register(new LongBaseSlopeTrackPieceBuilder(RctTrackElementType.FlatToDown60LongBase, Pitch.None, -Pitch.Slope60));
        catalog.Register(new LongBaseSlopeTrackPieceBuilder(RctTrackElementType.Down60ToFlatLongBase, -Pitch.Slope60, Pitch.None));

        catalog.RegisterMany(type => new CurveTrackPieceBuilder(type),
            RctTrackElementType.LeftCurvedLiftHill,
            RctTrackElementType.LeftQuarterTurn1Tile,
            RctTrackElementType.LeftQuarterTurn3Tiles,
            RctTrackElementType.LeftQuarterTurn3TilesCovered,
            RctTrackElementType.LeftQuarterTurn3TilesDown25,
            RctTrackElementType.LeftQuarterTurn3TilesUp25,
            RctTrackElementType.LeftQuarterTurn5Tiles,
            RctTrackElementType.LeftQuarterTurn5TilesCovered,
            RctTrackElementType.LeftQuarterTurn5TilesDown25,
            RctTrackElementType.LeftQuarterTurn5TilesUp25,
            RctTrackElementType.RightCurvedLiftHill,
            RctTrackElementType.RightQuarterTurn1Tile,
            RctTrackElementType.RightQuarterTurn3Tiles,
            RctTrackElementType.RightQuarterTurn3TilesCovered,
            RctTrackElementType.RightQuarterTurn3TilesDown25,
            RctTrackElementType.RightQuarterTurn3TilesUp25,
            RctTrackElementType.RightQuarterTurn5Tiles,
            RctTrackElementType.RightQuarterTurn5TilesCovered,
            RctTrackElementType.RightQuarterTurn5TilesDown25,
            RctTrackElementType.RightQuarterTurn5TilesUp25,
            RctTrackElementType.LeftQuarterHelixLargeUp,
            RctTrackElementType.RightQuarterHelixLargeUp,
            RctTrackElementType.LeftQuarterHelixLargeDown,
            RctTrackElementType.RightQuarterHelixLargeDown,
            RctTrackElementType.SBendLeft,
            RctTrackElementType.SBendLeftCovered,
            RctTrackElementType.SBendRight,
            RctTrackElementType.SBendRightCovered);

        catalog.RegisterMany(type => new BankedCurveTrackPieceBuilder(type),
            RctTrackElementType.BankedLeftQuarterTurn5Tiles,
            RctTrackElementType.BankedRightQuarterTurn5Tiles,
            RctTrackElementType.FlatToLeftBank,
            RctTrackElementType.FlatToRightBank,
            RctTrackElementType.LeftBankToLeftQuarterTurn3TilesUp25,
            RctTrackElementType.RightBankToRightQuarterTurn3TilesUp25,
            RctTrackElementType.LeftBankedQuarterTurn3TileDown25,
            RctTrackElementType.LeftBankedQuarterTurn3Tiles,
            RctTrackElementType.LeftBankedQuarterTurn3TileUp25,
            RctTrackElementType.LeftBankedQuarterTurn5TileDown25,
            RctTrackElementType.LeftBankedQuarterTurn5TileUp25,
            RctTrackElementType.LeftBankToFlat,
            RctTrackElementType.LeftEighthBankToDiag,
            RctTrackElementType.LeftEighthBankToDiagDown25,
            RctTrackElementType.LeftEighthBankToDiagUp25,
            RctTrackElementType.LeftEighthBankToOrthogonal,
            RctTrackElementType.LeftEighthBankToOrthogonalDown25,
            RctTrackElementType.LeftEighthBankToOrthogonalUp25,
            RctTrackElementType.LeftEighthToDiag,
            RctTrackElementType.LeftEighthToDiagDown25,
            RctTrackElementType.LeftEighthToDiagUp25,
            RctTrackElementType.LeftEighthToOrthogonal,
            RctTrackElementType.LeftEighthToOrthogonalDown25,
            RctTrackElementType.LeftEighthToOrthogonalUp25,
            RctTrackElementType.RightBankedQuarterTurn3TileDown25,
            RctTrackElementType.RightBankedQuarterTurn3Tiles,
            RctTrackElementType.RightBankedQuarterTurn3TileUp25,
            RctTrackElementType.RightBankedQuarterTurn5TileDown25,
            RctTrackElementType.RightBankedQuarterTurn5TileUp25,
            RctTrackElementType.RightBankToFlat,
            RctTrackElementType.RightEighthBankToDiag,
            RctTrackElementType.RightEighthBankToDiagDown25,
            RctTrackElementType.RightEighthBankToDiagUp25,
            RctTrackElementType.RightEighthBankToOrthogonal,
            RctTrackElementType.RightEighthBankToOrthogonalDown25,
            RctTrackElementType.RightEighthBankToOrthogonalUp25,
            RctTrackElementType.RightEighthToDiag,
            RctTrackElementType.RightEighthToDiagDown25,
            RctTrackElementType.RightEighthToDiagUp25,
            RctTrackElementType.RightEighthToOrthogonal,
            RctTrackElementType.RightEighthToOrthogonalDown25,
            RctTrackElementType.RightEighthToOrthogonalUp25,
            RctTrackElementType.LeftQuarterBankedHelixLargeUp,
            RctTrackElementType.RightQuarterBankedHelixLargeUp,
            RctTrackElementType.LeftQuarterBankedHelixLargeDown,
            RctTrackElementType.RightQuarterBankedHelixLargeDown);

        catalog.RegisterMany(type => new SteepQuarterTurnTrackPieceBuilder(type),
            RctTrackElementType.LeftQuarterTurn1TileDown60,
            RctTrackElementType.LeftQuarterTurn1TileUp60,
            RctTrackElementType.RightQuarterTurn1TileDown60,
            RctTrackElementType.RightQuarterTurn1TileUp60);

        catalog.RegisterMany(type => new HelixTrackPieceBuilder(type),
            RctTrackElementType.LeftHalfBankedHelixDownLarge,
            RctTrackElementType.LeftHalfBankedHelixDownSmall,
            RctTrackElementType.LeftHalfBankedHelixUpLarge,
            RctTrackElementType.LeftHalfBankedHelixUpSmall,
            RctTrackElementType.RightHalfBankedHelixDownLarge,
            RctTrackElementType.RightHalfBankedHelixDownSmall,
            RctTrackElementType.RightHalfBankedHelixUpLarge,
            RctTrackElementType.RightHalfBankedHelixUpSmall);

        catalog.Register(new DiagonalFlatTrackPieceBuilder());
        catalog.RegisterMany(type => new DiagonalTrackPieceBuilder(type),
            RctTrackElementType.DiagBlockBrakes,
            RctTrackElementType.DiagBrakes,
            RctTrackElementType.DiagDown25,
            RctTrackElementType.DiagDown25ToDown60,
            RctTrackElementType.DiagDown25ToFlat,
            RctTrackElementType.DiagDown25ToLeftBank,
            RctTrackElementType.DiagDown25ToRightBank,
            RctTrackElementType.DiagDown25ToLeftBankedDown25,
            RctTrackElementType.DiagDown25ToRightBankedDown25,
            RctTrackElementType.DiagDown60,
            RctTrackElementType.DiagDown60ToDown25,
            RctTrackElementType.DiagDown60ToFlat,
            RctTrackElementType.DiagDown60ToFlatLongBase,
            RctTrackElementType.DiagFlatToDown25,
            RctTrackElementType.DiagFlatToDown60,
            RctTrackElementType.DiagFlatToDown60LongBase,
            RctTrackElementType.DiagFlatToLeftBank,
            RctTrackElementType.DiagFlatToRightBank,
            RctTrackElementType.DiagFlatToLeftBankedUp25,
            RctTrackElementType.DiagFlatToRightBankedUp25,
            RctTrackElementType.DiagFlatToLeftBankedDown25,
            RctTrackElementType.DiagFlatToRightBankedDown25,
            RctTrackElementType.DiagFlatToUp25,
            RctTrackElementType.DiagFlatToUp60,
            RctTrackElementType.DiagFlatToUp60LongBase,
            RctTrackElementType.DiagLeftBank,
            RctTrackElementType.DiagLeftBankToDown25,
            RctTrackElementType.DiagLeftBankToFlat,
            RctTrackElementType.DiagLeftBankToUp25,
            RctTrackElementType.DiagLeftBankedUp25ToUp25,
            RctTrackElementType.DiagRightBankedUp25ToUp25,
            RctTrackElementType.DiagLeftBankedDown25ToDown25,
            RctTrackElementType.DiagRightBankedDown25ToDown25,
            RctTrackElementType.DiagLeftBankedFlatToLeftBankedUp25,
            RctTrackElementType.DiagRightBankedFlatToRightBankedUp25,
            RctTrackElementType.DiagLeftBankedUp25ToLeftBankedFlat,
            RctTrackElementType.DiagRightBankedUp25ToRightBankedFlat,
            RctTrackElementType.DiagLeftBankedFlatToLeftBankedDown25,
            RctTrackElementType.DiagRightBankedFlatToRightBankedDown25,
            RctTrackElementType.DiagLeftBankedDown25ToLeftBankedFlat,
            RctTrackElementType.DiagRightBankedDown25ToRightBankedFlat,
            RctTrackElementType.DiagLeftBankedUp25ToFlat,
            RctTrackElementType.DiagRightBankedUp25ToFlat,
            RctTrackElementType.DiagLeftBankedDown25ToFlat,
            RctTrackElementType.DiagRightBankedDown25ToFlat,
            RctTrackElementType.DiagRightBank,
            RctTrackElementType.DiagRightBankToDown25,
            RctTrackElementType.DiagRightBankToFlat,
            RctTrackElementType.DiagRightBankToUp25,
            RctTrackElementType.DiagUp25ToLeftBankedUp25,
            RctTrackElementType.DiagUp25ToRightBankedUp25,
            RctTrackElementType.DiagUp25LeftBanked,
            RctTrackElementType.DiagUp25RightBanked,
            RctTrackElementType.DiagDown25LeftBanked,
            RctTrackElementType.DiagDown25RightBanked,
            RctTrackElementType.DiagUp25,
            RctTrackElementType.DiagUp25ToFlat,
            RctTrackElementType.DiagUp25ToLeftBank,
            RctTrackElementType.DiagUp25ToRightBank,
            RctTrackElementType.DiagUp25ToUp60,
            RctTrackElementType.DiagUp60,
            RctTrackElementType.DiagUp60ToFlat,
            RctTrackElementType.DiagUp60ToFlatLongBase,
            RctTrackElementType.DiagUp60ToUp25);

        catalog.RegisterMany(type => new BankedSlopeTrackPieceBuilder(type),
            RctTrackElementType.Down25ToLeftBank,
            RctTrackElementType.Down25ToRightBank,
            RctTrackElementType.Down25LeftBanked,
            RctTrackElementType.Down25RightBanked,
            RctTrackElementType.Down25ToLeftBankedDown25,
            RctTrackElementType.Down25ToRightBankedDown25,
            RctTrackElementType.FlatToLeftBankedDown25,
            RctTrackElementType.FlatToRightBankedDown25,
            RctTrackElementType.FlatToLeftBankedUp25,
            RctTrackElementType.FlatToRightBankedUp25,
            RctTrackElementType.LeftBankToDown25,
            RctTrackElementType.LeftBankToUp25,
            RctTrackElementType.LeftBankedDown25ToDown25,
            RctTrackElementType.RightBankedDown25ToDown25,
            RctTrackElementType.LeftBankedDown25ToLeftBankedFlat,
            RctTrackElementType.RightBankedDown25ToRightBankedFlat,
            RctTrackElementType.LeftBankedDown25ToFlat,
            RctTrackElementType.RightBankedDown25ToFlat,
            RctTrackElementType.LeftBankedFlatToLeftBankedDown25,
            RctTrackElementType.RightBankedFlatToRightBankedDown25,
            RctTrackElementType.LeftBankedFlatToLeftBankedUp25,
            RctTrackElementType.RightBankedFlatToRightBankedUp25,
            RctTrackElementType.LeftBankedUp25ToUp25,
            RctTrackElementType.RightBankedUp25ToUp25,
            RctTrackElementType.LeftBankedUp25ToLeftBankedFlat,
            RctTrackElementType.RightBankedUp25ToRightBankedFlat,
            RctTrackElementType.LeftBankedUp25ToFlat,
            RctTrackElementType.RightBankedUp25ToFlat,
            RctTrackElementType.RightBankToDown25,
            RctTrackElementType.RightBankToUp25,
            RctTrackElementType.Up25ToLeftBank,
            RctTrackElementType.Up25ToRightBank,
            RctTrackElementType.Up25LeftBanked,
            RctTrackElementType.Up25RightBanked,
            RctTrackElementType.Up25ToLeftBankedUp25,
            RctTrackElementType.Up25ToRightBankedUp25);

        catalog.RegisterMany(type => new VerticalLoopTrackPieceBuilder(type),
            RctTrackElementType.LeftVerticalLoop,
            RctTrackElementType.RightVerticalLoop);

        catalog.RegisterMany(type => new VerticalQuarterTurnTrackPieceBuilder(type),
            RctTrackElementType.LeftQuarterTurn1TileUp90,
            RctTrackElementType.RightQuarterTurn1TileUp90,
            RctTrackElementType.LeftQuarterTurn1TileDown90,
            RctTrackElementType.RightQuarterTurn1TileDown90);

        catalog.RegisterMany(type => new QuarterLoopTrackPieceBuilder(type),
            RctTrackElementType.Up90ToInvertedFlatQuarterLoop,
            RctTrackElementType.InvertedFlatToDown90QuarterLoop,
            RctTrackElementType.MultiDimUp90ToInvertedFlatQuarterLoop,
            RctTrackElementType.MultiDimFlatToDown90QuarterLoop,
            RctTrackElementType.MultiDimInvertedFlatToDown90QuarterLoop,
            RctTrackElementType.MultiDimInvertedUp90ToFlatQuarterLoop);

        catalog.RegisterMany(type => new HalfLoopTrackPieceBuilder(type),
            RctTrackElementType.HalfLoopDown,
            RctTrackElementType.HalfLoopUp);

        catalog.RegisterMany(type => new MediumHalfLoopTrackPieceBuilder(type),
            RctTrackElementType.LeftMediumHalfLoopDown,
            RctTrackElementType.LeftMediumHalfLoopUp,
            RctTrackElementType.RightMediumHalfLoopDown,
            RctTrackElementType.RightMediumHalfLoopUp);

        catalog.RegisterMany(type => new LargeHalfLoopTrackPieceBuilder(type),
            RctTrackElementType.LeftLargeHalfLoopDown,
            RctTrackElementType.LeftLargeHalfLoopUp,
            RctTrackElementType.RightLargeHalfLoopDown,
            RctTrackElementType.RightLargeHalfLoopUp);

        catalog.RegisterMany(type => new CorkscrewTrackPieceBuilder(type),
            RctTrackElementType.LeftCorkscrewDown,
            RctTrackElementType.LeftCorkscrewUp,
            RctTrackElementType.RightCorkscrewDown,
            RctTrackElementType.RightCorkscrewUp,
            RctTrackElementType.LeftLargeCorkscrewDown,
            RctTrackElementType.LeftLargeCorkscrewUp,
            RctTrackElementType.RightLargeCorkscrewDown,
            RctTrackElementType.RightLargeCorkscrewUp);

        catalog.RegisterMany(type => new ZeroGRollTrackPieceBuilder(type),
            RctTrackElementType.LeftZeroGRollUp,
            RctTrackElementType.RightZeroGRollUp,
            RctTrackElementType.LeftZeroGRollDown,
            RctTrackElementType.RightZeroGRollDown,
            RctTrackElementType.LeftLargeZeroGRollUp,
            RctTrackElementType.RightLargeZeroGRollUp,
            RctTrackElementType.LeftLargeZeroGRollDown,
            RctTrackElementType.RightLargeZeroGRollDown);

        catalog.RegisterMany(type => new BarrelRollTrackPieceBuilder(type),
            RctTrackElementType.LeftBarrelRollUpToDown,
            RctTrackElementType.RightBarrelRollUpToDown,
            RctTrackElementType.LeftBarrelRollDownToUp,
            RctTrackElementType.RightBarrelRollDownToUp);

        catalog.RegisterMany(type => new TwistTrackPieceBuilder(type),
            RctTrackElementType.LeftTwistDownToUp,
            RctTrackElementType.LeftTwistUpToDown,
            RctTrackElementType.RightTwistDownToUp,
            RctTrackElementType.RightTwistUpToDown,
            RctTrackElementType.LeftFlyerTwistUp,
            RctTrackElementType.RightFlyerTwistUp,
            RctTrackElementType.LeftFlyerTwistDown,
            RctTrackElementType.RightFlyerTwistDown);

        return catalog;
    }

    private void Register(ITrackPieceMeshBuilder builder) => builders.Add(builder.PieceType, builder);

    private void RegisterMany<TBuilder>(Func<RctTrackElementType, TBuilder> createBuilder, params RctTrackElementType[] pieceTypes)
        where TBuilder : ITrackPieceMeshBuilder
    {
        foreach (var pieceType in pieceTypes)
            Register(createBuilder(pieceType));
    }
}
