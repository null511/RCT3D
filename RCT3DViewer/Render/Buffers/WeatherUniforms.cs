using System.Numerics;
using System.Runtime.InteropServices;

namespace RCT3D.Render.Buffers;

[StructLayout(LayoutKind.Sequential)]
public struct WeatherUniforms
{
    public float Precipitation;
    public float Gloom;
    public float SnowFraction;
    public float MapReady;
    public Matrix4x4 MapViewProjection;
    public Vector2 WindSlope;
    public Vector2 TexturePhase;
    public Vector4 MapParameters;
    public Vector4 SheetParameters;
    public float Wetness;
    public float WindAnimation;
    public float WindStrength;
    public float SurfaceSnow;
}
