using System.Numerics;
using System.Runtime.InteropServices;
using Serilog;

namespace RCT3D.Render.Rides.Tracks;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct TrackVertex(Vector3 position, Vector3 normal, TrackRgba8 color, byte roughness, byte metalness)
{
    public Vector3 Position = position;
    public Vector3 Normal = normal;
    public TrackRgba8 Color = color;
    public byte Roughness = roughness;
    public byte Metalness = metalness;
}

internal sealed record TrackMeshRegionRange(RenderRegionCoordinate Coordinate, RenderRegionIndexRange?[] LodRanges);

internal sealed record TrackMeshData(
    TrackVertex[] Vertices,
    uint[] Indices,
    RenderRegionIndexRange[] Regions,
    TrackMeshRegionRange[]? LodRegions = null)
{
    public static TrackMeshData CombineLods(TrackMeshData[] meshes)
    {
        if (meshes.Length != TrackLod.Count)
            throw new ArgumentException("Track mesh count must match the LOD count.", nameof(meshes));

        var vertices = new List<TrackVertex>();
        var indices = new List<uint>();
        var regions = new Dictionary<RenderRegionCoordinate, RenderRegionIndexRange?[]>();

        for (var lod = 0; lod < meshes.Length; lod++) {
            var mesh = meshes[lod];
            var vertexOffset = checked((uint)vertices.Count);
            var indexOffset = checked((uint)indices.Count);
            vertices.AddRange(mesh.Vertices);
            foreach (var index in mesh.Indices)
                indices.Add(checked(index + vertexOffset));

            foreach (var range in mesh.Regions) {
                if (!regions.TryGetValue(range.Region, out var lodRanges)) {
                    lodRanges = new RenderRegionIndexRange?[TrackLod.Count];
                    regions.Add(range.Region, lodRanges);
                }

                lodRanges[lod] = range with { FirstIndex = checked(range.FirstIndex + indexOffset) };
            }
        }

        foreach (var (coordinate, lodRanges) in regions) {
            for (var lod = 0; lod < lodRanges.Length; lod++) {
                if (lodRanges[lod] is null)
                    Log.Warning("Mesh region {Region} has no geometry for LOD {Lod}; another available level will be used", coordinate, lod);
            }
        }

        return new TrackMeshData(
            vertices.ToArray(), indices.ToArray(), [],
            regions.Select(region => new TrackMeshRegionRange(region.Key, region.Value)).ToArray());
    }
}
