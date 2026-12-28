using Silk.NET.Maths;
using System.Numerics;
using System.Runtime.InteropServices;

namespace RCT3D.Render.Buffers;

[StructLayout(LayoutKind.Sequential)]
public struct SceneUniforms
{
    public Vector2D<uint> RenderDimensions;
    public Vector2 TaaJitter;
    public Vector4 SunDirection;
    public Vector4 SkyLightDirection;
    public Vector4 WaterColour;
    public uint FrameCounter;
    public float TaaSharpen;
    public float MipBias;
    public uint DebugView;
    public uint ShadowMappingEnabled;
    public uint TaaEnabled;
    public float BloomStrength;
    public uint SsaoEnabled;
    public Vector2 WaterOffset;
    public float WaterFlowPhase;
    public float WaterPadding;
}
