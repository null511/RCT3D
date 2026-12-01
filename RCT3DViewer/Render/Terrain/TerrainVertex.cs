using System.Numerics;
using System.Runtime.InteropServices;

namespace RCT3D.Render.Terrain;

[StructLayout(LayoutKind.Sequential)]
public struct TerrainVertex(Vector3 pos, Vector3 norm, Vector2 textureCoordinate, uint materialId, uint tint = uint.MaxValue)
{
    public Vector3 Position = pos;
    public Vector3 Normal = norm;
    public Vector2 TextureCoordinate = textureCoordinate;
    public float MaterialId = materialId;
    public uint Tint = tint;
}
