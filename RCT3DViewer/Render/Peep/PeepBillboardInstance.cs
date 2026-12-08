using System.Numerics;
using System.Runtime.InteropServices;

namespace RCT3D.Render.Peep;

[StructLayout(LayoutKind.Sequential)]
internal readonly struct PeepBillboardInstance(Vector3 position, Vector4 bodyRect, Vector4 accessoryRect,
    Vector2 size, Vector2 anchor, Vector2 pixelSize, Vector2 bodyOffset, Vector2 accessoryOffset, uint colours)
{
    public readonly Vector3 Position = position;
    public readonly Vector4 BodyRect = bodyRect;
    public readonly Vector4 AccessoryRect = accessoryRect;
    public readonly Vector2 Size = size;
    public readonly Vector2 Anchor = anchor;
    public readonly Vector2 PixelSize = pixelSize;
    public readonly Vector2 BodyOffset = bodyOffset;
    public readonly Vector2 AccessoryOffset = accessoryOffset;
    public readonly uint Colours = colours;
}
