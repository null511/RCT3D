using RCT3D.Render.Terrain;
using System.Numerics;

namespace RCT3D.Render.Rides.Tracks;

internal sealed class WaterPlaneMeshGeometry
{
    private readonly List<WaterVertex> vertices = new();
    private readonly List<uint> indices = new();
    private readonly List<RenderRegionIndexRange> regions = new();
    private RenderRegionCoordinate? region;
    private int firstVertex;
    private int firstIndex;

    public void BeginRegion(RenderRegionCoordinate region)
    {
        if (this.region.HasValue)
            throw new InvalidOperationException("A water mesh region is already open.");

        this.region = region;
        firstVertex = vertices.Count;
        firstIndex = indices.Count;
    }

    public void AddTile(int tileX, int tileY, float height)
    {
        var origin = checked((uint)vertices.Count);
        var tileSize = WorldUnits.TileSize;
        vertices.Add(new WaterVertex(new Vector3((tileX + 1) * tileSize, height, (tileY + 1) * tileSize), Vector3.UnitY));
        vertices.Add(new WaterVertex(new Vector3((tileX + 1) * tileSize, height, tileY * tileSize), Vector3.UnitY));
        vertices.Add(new WaterVertex(new Vector3(tileX * tileSize, height, (tileY + 1) * tileSize), Vector3.UnitY));
        vertices.Add(new WaterVertex(new Vector3(tileX * tileSize, height, tileY * tileSize), Vector3.UnitY));
        indices.Add(origin);
        indices.Add(origin + 2);
        indices.Add(origin + 1);
        indices.Add(origin + 1);
        indices.Add(origin + 2);
        indices.Add(origin + 3);
    }

    public void AddSweptPolyline(Vector2[] profile, TrackCenterlinePath centerline, TrackPartVertexBuilder? buildVertex, int lod)
    {
        if (profile.Length < 2 || centerline.Points.Length < 2 || centerline.Frames.Length != centerline.Points.Length)
            return;

        var firstProfileVertex = vertices.Count;
        var distances = buildVertex is null ? null : TrackCenterlineGeometry.GetCumulativeDistances(centerline.Points);
        for (var station = 0; station < centerline.Points.Length; station++) {
            var frame = centerline.Frames[station];
            var progress = distances is null ? 0.0f : TrackCenterlineGeometry.GetLocalProgress(distances[station], distances[^1]);
            foreach (var point in profile) {
                var position = centerline.Points[station] + frame.Side * point.X + frame.Up * point.Y;
                var normal = frame.Up;
                if (buildVertex is not null) {
                    var localPosition = new Vector3(point, 0.0f);
                    var localNormal = Vector3.UnitY;
                    buildVertex(ref localPosition, ref localNormal, progress, lod);
                    position = centerline.Points[station] + frame.Side * localPosition.X + frame.Up * localPosition.Y + frame.Tangent * localPosition.Z;
                    normal = Vector3.Normalize(frame.Side * localNormal.X + frame.Up * localNormal.Y + frame.Tangent * localNormal.Z);
                }

                vertices.Add(new WaterVertex(position, normal) {
                    Flow = frame.Tangent * (0.6f + 8.0f * MathF.Max(0.0f, -frame.Tangent.Y)),
                });
            }
        }

        for (var station = 0; station < centerline.Points.Length - 1; station++) {
            for (var edge = 0; edge < profile.Length - 1; edge++) {
                var current = checked((uint)(firstProfileVertex + station * profile.Length + edge));
                var nextStation = checked(current + (uint)profile.Length);

                indices.Add(current);
                indices.Add(nextStation + 1);
                indices.Add(nextStation);

                indices.Add(current);
                indices.Add(current + 1);
                indices.Add(nextStation + 1);
            }
        }
    }

    public void EndRegion()
    {
        if (!region.HasValue)
            throw new InvalidOperationException("No water mesh region is open.");

        if (indices.Count > firstIndex)
            regions.Add(RenderRegionMeshRanges.Create(region.Value, vertices, indices, firstVertex, firstIndex));

        region = null;
    }

    public WaterMeshData Build() => new(vertices.ToArray(), indices.ToArray(), regions.ToArray());
}
