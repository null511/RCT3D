using System.Runtime.InteropServices;

namespace RCT3D.Interop.Models;

// Sprite IDs correspond to native camera rotations 0..3; uint.MaxValue means absent.
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct RctPeepRenderData
{
    public ushort EntityId;
    public int X, Y, Z;
    public byte PrimaryColour, SecondaryColour, AccessoryColour, IsGuest;
    public uint SpriteId0, SpriteId1, SpriteId2, SpriteId3;
    public uint AccessoryId0, AccessoryId1, AccessoryId2, AccessoryId3;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct RctPeepRenderSpriteInfo
{
    public short Width, Height, OffsetX, OffsetY;
    public byte IsAccessory;
}
