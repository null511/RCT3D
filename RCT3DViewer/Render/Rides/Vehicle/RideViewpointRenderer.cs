using RCT3D.Render.Rides.Tracks;
using System.Numerics;
using System.Runtime.InteropServices;

namespace RCT3D.Render.Rides.Vehicle;

internal sealed class RideViewpointRenderer
{
    private const float AxisLength = 0.3f;

    private static readonly TrackRgba8 XColor = new(255, 0, 0, 255);
    private static readonly TrackRgba8 YColor = new(0, 255, 0, 255);
    private static readonly TrackRgba8 ZColor = new(0, 0, 255, 255);

    private readonly Dictionary<RenderRegionCoordinate, Region> regions = new();
    private readonly List<Region> activeRegions = new();
    private readonly List<TrackVertex> visibleVertices = new();


    public IEnumerable<(RenderRegionCoordinate Coordinate, AxisAlignedBounds Bounds)> Bounds =>
        activeRegions.Select(region => (region.Coordinate, region.Bounds));

    public void Prepare(IEnumerable<VehiclePose> poses, int mapWidth, int mapHeight)
    {
        foreach (var pose in poses) {
            if (!pose.IsVisible || pose.Definition.Seats.Length == 0) continue;

            var tileX = (int)MathF.Floor(pose.Position.X / WorldUnits.TileSize);
            var tileY = (int)MathF.Floor(pose.Position.Z / WorldUnits.TileSize);
            if ((uint)tileX >= (uint)mapWidth || (uint)tileY >= (uint)mapHeight) continue;

            var coordinate = new RenderRegionCoordinate(
                tileX / RenderRegionLayout.RegionSizeInTiles, tileY / RenderRegionLayout.RegionSizeInTiles);

            if (!regions.TryGetValue(coordinate, out var region)) {
                region = new Region(coordinate);
                regions.Add(coordinate, region);
            }

            if (region.Vertices.Count == 0)
                activeRegions.Add(region);

            foreach (var seat in pose.Definition.Seats) {
                var rotation = seat.RotationMatrix * pose.ModelRotation;
                var x = Vector3.TransformNormal(Vector3.UnitX * AxisLength, rotation);
                var y = Vector3.TransformNormal(Vector3.UnitY * AxisLength, rotation);
                var z = Vector3.TransformNormal(Vector3.UnitZ * AxisLength, rotation);
                var origin = pose.GetCameraPosition(seat.Position);
                region.AddLine(origin, origin + x, XColor);
                region.AddLine(origin, origin + y, YColor);
                region.AddLine(origin, origin + z, ZColor);
            }
        }
    }

    public ReadOnlySpan<TrackVertex> GetVisibleVertices(IReadOnlyDictionary<RenderRegionCoordinate, ParkRenderRegion> renderRegions)
    {
        visibleVertices.Clear();

        foreach (var region in activeRegions) {
            var renderRegion = renderRegions[region.Coordinate];
            if (renderRegion.CameraVisible && renderRegion.RideVehiclesInRange)
                visibleVertices.AddRange(region.Vertices);
        }

        return CollectionsMarshal.AsSpan(visibleVertices);
    }

    public void ClearFrame()
    {
        foreach (var region in activeRegions)
            region.Vertices.Clear();

        activeRegions.Clear();
        visibleVertices.Clear();
    }

    public void Clear()
    {
        ClearFrame();
        regions.Clear();
    }

    private sealed class Region(RenderRegionCoordinate coordinate)
    {
        public RenderRegionCoordinate Coordinate { get; } = coordinate;
        public List<TrackVertex> Vertices { get; } = new();
        public AxisAlignedBounds Bounds { get; private set; }


        public void AddLine(Vector3 start, Vector3 end, TrackRgba8 color)
        {
            Bounds = Vertices.Count == 0 ? new AxisAlignedBounds(start, start) : Bounds;
            Bounds = Bounds.Encapsulate(start).Encapsulate(end);

            Vertices.Add(new TrackVertex(start, Vector3.UnitY, color, 255, 0));
            Vertices.Add(new TrackVertex(end, Vector3.UnitY, color, 255, 0));
        }
    }
}
