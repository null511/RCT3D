using System.Runtime.InteropServices;

namespace RCT3D.Interop.Models;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct RctWallSceneryData
{
    public int TileX;
    public int TileY;
    public byte BaseHeight;
    public byte Direction;
    public byte Slope;
    public byte Height;
    public byte PrimaryPaletteIndex;
    public byte SecondaryPaletteIndex;
    public byte TertiaryPaletteIndex;
    public byte Reserved;
    public uint ObjectIdHash;
}
