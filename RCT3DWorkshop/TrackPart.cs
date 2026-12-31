using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Workshop;

// Clearances are the native TED sequence positions in RCT coordinate units. Every piece starts at z = 0.
internal sealed record TrackVariant(
    string Name,
    RctTrackElementType Type,
    bool IsUp,
    (int X, int Y, int Z)[] Clearances,
    int EndZ,
    sbyte RotationEnd);

internal sealed record TrackPart(
    string Name,
    string FileName,
    Func<RctTrackElementType, TrackPieceShape, TrackPieceMeshBuilder> CreateBuilder,
    TrackVariant[] Variants,
    string? LowerLabel = null,
    string? UpperLabel = null)
{
    public static readonly TrackPart[] All = [
        new("Vertical loop", TrackPieceShape.VerticalLoopFileName,
            (type, shape) => new VerticalLoopTrackPieceBuilder(type) { Shape = shape },
            Handed("", RctTrackElementType.LeftVerticalLoop, RctTrackElementType.RightVerticalLoop, true,
                [(0, 0, 0), (-32, 0, 16), (-64, 0, 32), (-32, 0, 120), (-32, -32, 120),
                    (0, 0, 120), (0, -32, 120), (32, -32, 32), (0, -32, 16), (-32, -32, 0)],
                0, 0, 0),
            "Entry/exit", "Apex"),
        new("Small half-loop", TrackPieceShape.HalfLoopFileName,
            (type, shape) => new HalfLoopTrackPieceBuilder(type) { Shape = shape },
            [
                new("Up", RctTrackElementType.HalfLoopUp, true,
                    [(0, 0, 0), (-32, 0, 16), (-64, 0, 32), (-32, 0, 120)], 152, 2),
                new("Down", RctTrackElementType.HalfLoopDown, false,
                    [(0, 0, -32), (-32, 0, -120), (0, 0, -136), (32, 0, -152)], -152, 2),
            ]),
        new("Medium half-loop", TrackPieceShape.MediumHalfLoopFileName,
            (type, shape) => new MediumHalfLoopTrackPieceBuilder(type) { Shape = shape },
            [
                .. Handed(" up", RctTrackElementType.LeftMediumHalfLoopUp, RctTrackElementType.RightMediumHalfLoopUp, true,
                    [(0, 0, 0), (-32, 0, 16), (-64, 0, 56), (-64, -32, 56), (-32, -32, 168)], 216, 2, 2),
                .. Handed(" down", RctTrackElementType.LeftMediumHalfLoopDown, RctTrackElementType.RightMediumHalfLoopDown, false,
                    [(0, 0, -48), (-32, 0, -160), (-32, -32, -160), (0, -32, -200), (32, -32, -216)], -216, 2, 2),
            ]),
        new("Large half-loop", TrackPieceShape.LargeHalfLoopFileName,
            (type, shape) => new LargeHalfLoopTrackPieceBuilder(type) { Shape = shape },
            [
                .. Handed(" up", RctTrackElementType.LeftLargeHalfLoopUp, RctTrackElementType.RightLargeHalfLoopUp, true,
                    [(0, 0, 0), (-32, 0, 16), (-64, 0, 32), (-96, 0, 64), (-128, -32, 120), (-96, -32, 64), (-64, -32, 248)],
                    280, 2, 2),
                .. Handed(" down", RctTrackElementType.LeftLargeHalfLoopDown, RctTrackElementType.RightLargeHalfLoopDown, false,
                    [(0, 0, -32), (-32, 0, -216), (-64, 0, -160), (-32, -32, -216), (0, -32, -248), (32, -32, -264), (64, -32, -280)],
                    -280, 2, 2),
            ]),
        new("Quarter loop", TrackPieceShape.QuarterLoopFileName,
            (type, shape) => new QuarterLoopTrackPieceBuilder(type) { Shape = shape },
            [
                new("Up 90 to inverted", RctTrackElementType.Up90ToInvertedFlatQuarterLoop, true,
                    [(0, 0, 0), (32, 0, 56), (64, 0, 96)], 128, 2),
                new("Inverted to down 90", RctTrackElementType.InvertedFlatToDown90QuarterLoop, false,
                    [(0, 0, -32), (-32, 0, -72), (-64, 0, -128), (-96, 0, -128)], -128, 2),
                new("Multi-Dim up 90 to inverted", RctTrackElementType.MultiDimUp90ToInvertedFlatQuarterLoop, true,
                    [(0, 0, 0), (32, 0, 56), (64, 0, 96)], 96, 2),
                new("Multi-Dim inverted up 90 to flat", RctTrackElementType.MultiDimInvertedUp90ToFlatQuarterLoop, true,
                    [(0, 0, 32), (32, 0, 88), (64, 0, 128)], 128, 2),
                new("Multi-Dim inverted to down 90", RctTrackElementType.MultiDimInvertedFlatToDown90QuarterLoop, false,
                    [(0, 0, 0), (-32, 0, -40), (-64, 0, -96), (-96, 0, -96)], -96, 2),
                new("Multi-Dim flat to down 90", RctTrackElementType.MultiDimFlatToDown90QuarterLoop, false,
                    [(0, 0, -32), (-32, 0, -72), (-64, 0, -128), (-96, 0, -128)], -128, 2),
            ]),
        Corkscrew("Corkscrew", TrackPieceShape.CorkscrewFileName,
            RctTrackElementType.LeftCorkscrewUp, RctTrackElementType.RightCorkscrewUp,
            RctTrackElementType.LeftCorkscrewDown, RctTrackElementType.RightCorkscrewDown,
            [(0, 0, 0), (-32, 0, 24), (-32, -32, 48)],
            [(0, 0, -32), (-32, 0, -56), (-32, -32, -80)],
            80),
        Corkscrew("Large corkscrew", TrackPieceShape.LargeCorkscrewFileName,
            RctTrackElementType.LeftLargeCorkscrewUp, RctTrackElementType.RightLargeCorkscrewUp,
            RctTrackElementType.LeftLargeCorkscrewDown, RctTrackElementType.RightLargeCorkscrewDown,
            [(0, 0, 0), (-32, 0, 8), (-64, 0, 32), (-32, -32, 32), (-64, -32, 48), (-64, -64, 72)],
            [(0, 0, -40), (-32, 0, -64), (-32, -32, -80), (-64, 0, -80), (-64, -32, -104), (-64, -64, -112)],
            112),
    ];

    private static TrackPart Corkscrew(string name, string fileName,
        RctTrackElementType leftUp, RctTrackElementType rightUp,
        RctTrackElementType leftDown, RctTrackElementType rightDown,
        (int X, int Y, int Z)[] upClearances, (int X, int Y, int Z)[] downClearances, int height) =>
        new(name, fileName,
            (type, shape) => new CorkscrewTrackPieceBuilder(type) { Shape = shape },
            [
                .. Handed(" up", leftUp, rightUp, true, upClearances, height, 3, 1),
                .. Handed(" down", leftDown, rightDown, false, downClearances, -height, 3, 1),
            ]);

    // Right-hand pieces mirror the left-hand clearances.
    private static TrackVariant[] Handed(string suffix, RctTrackElementType left, RctTrackElementType right, bool isUp,
        (int X, int Y, int Z)[] leftClearances, int endZ, sbyte leftRotationEnd, sbyte rightRotationEnd) => [
            new("Left" + suffix, left, isUp, leftClearances, endZ, leftRotationEnd),
            new("Right" + suffix, right, isUp,
                leftClearances.Select(p => (p.X, -p.Y, p.Z)).ToArray(), endZ, rightRotationEnd),
        ];
}
