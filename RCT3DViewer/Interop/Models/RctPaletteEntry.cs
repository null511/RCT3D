using System.Runtime.InteropServices;

namespace RCT3D.Interop.Models;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct RctPaletteEntry
{
    public byte Red;
    public byte Green;
    public byte Blue;
    public byte Alpha;
}
