using System.Numerics;
using System.Runtime.InteropServices;

namespace RCT3D.Render.StaticLighting;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct StaticLightGridParameters(Vector4 OriginAndInverseBinSize, uint Width, uint Height, uint Depth, float LookupBias);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct StaticLightBin(uint Offset, uint Count);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct StaticGpuLight(Vector3 Position, float Range, uint Color);

internal sealed record StaticLightData(StaticLightGridParameters Parameters, StaticLightBin[] Bins, StaticGpuLight[] Lights, uint[] Indices);
