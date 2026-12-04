using RCT3D.Interop.Models;
using RCT3D.Render.Paths.Meshing;
using System.Numerics;

namespace RCT3D.Render.Paths.Builders;

internal sealed class SpacePathGeometryBuilder(PathMaterialLibrary materials) : PathTypeGeometryBuilder(materials)
{
    public const float SupportHalfWidth = 0.16f;

    protected override void AddRailingEdge(RCTTilePathData path, byte direction, Vector3 start, Vector3 end, float baseHeight, PathRailingMeshGeometry geometry)
    {
        BuildRailingEdge(path, direction, start, end, baseHeight, 5, geometry);
    }

    protected override void AddSupports(RCTTilePathData path, RCTTileSurfaceData surface, PathRailingMeshGeometry geometry, PathSupportStationRegistry supportStations, float? supportBaseHeight)
    {
        var x = (path.TileX + 0.5f) * WorldUnits.TileSize;
        var z = (path.TileY + 0.5f) * WorldUnits.TileSize;

        var bottom = GetSurfaceHeight(surface, path.TileX, path.TileY, x, z);
        var top = GetPathHeight(path, x, z);

        if (top <= bottom + HeightEpsilon) return;

        if (top > bottom + HeightEpsilon)
            AddBox(new Vector3(x, bottom, z), SupportHalfWidth, top, 0, geometry);
    }
}
