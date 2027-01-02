using RCT3D.Interop.Models;

namespace RCT3D.Workshop;

internal sealed record TrackTurnPreview(string Name, TrackVariant[] Variants, bool Banked = false)
{
    public static readonly TrackTurnPreview[] All = [
        new("1-tile turn", Handed("", RctTrackElementType.LeftQuarterTurn1Tile,
            RctTrackElementType.RightQuarterTurn1Tile, [(0, 0, 0)], 0)),
        new("3-tile turn", [
            .. Handed(" flat", RctTrackElementType.LeftQuarterTurn3Tiles, RctTrackElementType.RightQuarterTurn3Tiles,
                [(0, 0, 0), (0, -32, 0), (-32, 0, 0), (-32, -32, 0)], 0),
            .. Handed(" up 25", RctTrackElementType.LeftQuarterTurn3TilesUp25, RctTrackElementType.RightQuarterTurn3TilesUp25,
                [(0, 0, 0), (0, -32, 16), (-32, 0, 16), (-32, -32, 16)], 32),
            .. Handed(" down 25", RctTrackElementType.LeftQuarterTurn3TilesDown25, RctTrackElementType.RightQuarterTurn3TilesDown25,
                [(0, 0, 0), (0, -32, 0), (-32, 0, 0), (-32, -32, -16)], -32),
        ]),
        new("Banked 3-tile turn", Handed("", RctTrackElementType.LeftBankedQuarterTurn3Tiles,
            RctTrackElementType.RightBankedQuarterTurn3Tiles,
            [(0, 0, 0), (0, -32, 0), (-32, 0, 0), (-32, -32, 0)], 0), true),
        new("5-tile turn", [
            .. Handed(" flat", RctTrackElementType.LeftQuarterTurn5Tiles, RctTrackElementType.RightQuarterTurn5Tiles,
                [(0, 0, 0), (0, -32, 0), (-32, 0, 0), (-32, -32, 0), (-32, -64, 0), (-64, -32, 0), (-64, -64, 0)], 0),
            .. Handed(" up 25", RctTrackElementType.LeftQuarterTurn5TilesUp25, RctTrackElementType.RightQuarterTurn5TilesUp25,
                [(0, 0, 0), (0, -32, 16), (-32, 0, 16), (-32, -32, 24), (-32, -64, 48), (-64, -32, 32), (-64, -64, 48)], 64),
            .. Handed(" down 25", RctTrackElementType.LeftQuarterTurn5TilesDown25, RctTrackElementType.RightQuarterTurn5TilesDown25,
                [(0, 0, 0), (0, -32, 0), (-32, 0, -16), (-32, -32, -24), (-32, -64, -32), (-64, -32, -32), (-64, -64, -48)], -64),
        ]),
        new("Banked 5-tile turn", Handed("", RctTrackElementType.BankedLeftQuarterTurn5Tiles,
            RctTrackElementType.BankedRightQuarterTurn5Tiles,
            [(0, 0, 0), (0, -32, 0), (-32, 0, 0), (-32, -32, 0), (-32, -64, 0), (-64, -32, 0), (-64, -64, 0)], 0), true),
    ];

    // Native TrackData.cpp sequence clearances, with descending pieces rebased to their entry height.
    private static TrackVariant[] Handed(string suffix, RctTrackElementType left, RctTrackElementType right,
        (int X, int Y, int Z)[] clearances, int endZ) => [
        new("Left" + suffix, left, endZ >= 0, clearances, endZ, 3),
        new("Right" + suffix, right, endZ >= 0,
            clearances.Select(p => (p.X, -p.Y, p.Z)).ToArray(), endZ, 1),
    ];
}
