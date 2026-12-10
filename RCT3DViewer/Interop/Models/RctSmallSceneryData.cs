using System.Runtime.InteropServices;

namespace RCT3D.Interop.Models;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct RctSmallSceneryData
{
    public int X;
    public int Y;
    public int Z;
    public uint ObjectIdHash;
    public byte Direction;
    public byte PrimaryPaletteIndex;
    public byte SecondaryPaletteIndex;
    public byte TertiaryPaletteIndex;
}
