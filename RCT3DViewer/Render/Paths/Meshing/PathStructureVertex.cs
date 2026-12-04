using System.Numerics;
using System.Runtime.InteropServices;

namespace RCT3D.Render.Paths.Meshing;

[StructLayout(LayoutKind.Sequential)]
public struct PathStructureVertex(Vector3 position, Vector3 normal, Vector2 textureCoordinate, float materialId)
{
    public Vector3 Position = position;
    public Vector3 Normal = normal;
    public Vector2 TextureCoordinate = textureCoordinate;
    public float MaterialId = materialId;
}
