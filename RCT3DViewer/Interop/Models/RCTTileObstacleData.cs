using System.Runtime.InteropServices;

namespace RCT3D.Interop.Models;

public enum RctObstacleKind : byte
{
    Other,
    Wall,
    SmallScenery,
    LargeScenery,
}

[Flags]
public enum RctSceneryFlags : byte
{
    OccupiesFullTile = 1,
    VOffsetCentre = 2,
    AllowSupportsAbove = 4,
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct RctTileObstacleData
{
    public int TileX;
    public int TileY;
    public byte BaseHeight;
    public byte ClearanceHeight;
    public RctObstacleKind Kind;
    public RctSceneryFlags SceneryFlags;
    public byte OccupiedQuadrants;
    public int SupportZ;
}
