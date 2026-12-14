using RCT3D.Interop.Models;
using System.Numerics;

namespace RCT3D.Render.Paths.Meshing;

internal sealed class PathRailingMeshGeometry(float pixelRow) : IPathGeometryWriter
{
    private readonly List<RenderRegionIndexRange> regions = new();
    private readonly List<PathStructureVertex> vertices = new();
    private readonly List<uint> indices = new();

    private RenderRegionCoordinate region;
    private int firstVertex;
    private int firstIndex;

    public uint Material { get; set; }
    public Dictionary<(int X, int Y), List<RctTilePathData>> RailingPaths { get; set; } = new();

    private Vector2 MapUv(Vector2 uv) => new(uv.X / 64f, (pixelRow + uv.Y) / 128f);

    public void BeginRegion(RenderRegionCoordinate value)
    {
        region = value;
        firstVertex = vertices.Count;
        firstIndex = indices.Count;
    }

    public void EndRegion()
    {
        if (indices.Count > firstIndex)
            regions.Add(RenderRegionMeshRanges.Create(region, vertices, indices, firstVertex, firstIndex));
    }

    public PathRailingMeshData Build() => new(vertices.ToArray(), indices.ToArray(), regions.ToArray());

    public uint AddIndexedVertex(Vector3 position, Vector3 normal, Vector2 uv, uint material)
    {
        var index = (uint)vertices.Count;
        vertices.Add(new PathStructureVertex(position, normal, MapUv(uv), Material));
        return index;
    }

    public void AddIndexedTriangle(uint a, uint b, uint c)
    {
        indices.Add(a);
        indices.Add(b);
        indices.Add(c);
    }

    public void AddTriangle(
        Vector3 a, Vector2 uvA, Vector3 b, Vector2 uvB, Vector3 c, Vector2 uvC,
        uint material, Vector3? expectedNormal = null)
    {
        var normal = expectedNormal ?? Vector3.Normalize(Vector3.Cross(b - a, c - a));
        if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) < 0.0f)
            (b, c, uvB, uvC) = (c, b, uvC, uvB);

        var firstIndex = (uint)vertices.Count;
        vertices.Add(new PathStructureVertex(a, normal, MapUv(uvA), Material));
        vertices.Add(new PathStructureVertex(b, normal, MapUv(uvB), Material));
        vertices.Add(new PathStructureVertex(c, normal, MapUv(uvC), Material));

        indices.Add(firstIndex);
        indices.Add(firstIndex + 2);
        indices.Add(firstIndex + 1);
    }

    public void AddPrismFace(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 prismCenter, uint material)
    {
        var faceCenter = (a + b + c + d) * 0.25f;
        var normal = Vector3.Normalize(faceCenter - prismCenter);
        var flipU = Vector3.Dot(Vector3.Cross(b - a, c - a), normal) > 0f;
        var uvA = flipU ? Vector2.UnitX : Vector2.Zero;
        var uvB = flipU ? Vector2.Zero : Vector2.UnitX;
        var uvC = flipU ? Vector2.UnitY : Vector2.One;
        var uvD = flipU ? Vector2.One : Vector2.UnitY;
        AddTriangle(a, uvA, b, uvB, c, uvC, material, normal);
        AddTriangle(a, uvA, c, uvC, d, uvD, material, normal);
    }
}
