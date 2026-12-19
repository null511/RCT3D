using RCT3D.Render.Rides.Tracks;

namespace RCT3D.Render.Rides.Supports;

internal sealed record RideSupportMeshData(
    TrackVertex[] Vertices, uint[] Indices, RenderRegionIndexRange[] Regions,
    TrackMeshRegionRange[]? LodRegions = null)
{
    public static RideSupportMeshData CombineLods(RideSupportMeshData[] meshes)
    {
        var packed = TrackMeshData.CombineLods(meshes.Select(mesh =>
            new TrackMeshData(mesh.Vertices, mesh.Indices, mesh.Regions)).ToArray());
        return new RideSupportMeshData(packed.Vertices, packed.Indices, packed.Regions, packed.LodRegions);
    }
}
