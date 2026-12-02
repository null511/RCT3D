using System.Numerics;
using System.Runtime.InteropServices;

namespace RCT3D.Render.Buffers;

[StructLayout(LayoutKind.Sequential)]
public struct TemporalUniforms
{
    public Matrix4x4 CurrentViewToPreviousClip;
    public Matrix4x4 PreviousViewProjection;
    public uint TaaHistoryValid;
}
