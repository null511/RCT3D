using System.Numerics;
using System.Runtime.InteropServices;

namespace RCT3D.Render.Lighting;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct LightGridParameters(Vector4 OriginAndInverseBinSize, uint Width, uint Height, uint Depth, float LookupBias);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct LightBin(uint Offset, uint Count);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuLight(Vector3 Position, float Range, uint Color);

internal sealed record LightData(LightGridParameters Parameters, LightBin[] Bins, GpuLight[] Lights, uint[] Indices)
{
    public bool Overflowed { get; init; }
}
