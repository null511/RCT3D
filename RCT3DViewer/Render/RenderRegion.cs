using RCT3D.Render.Paths.Meshing;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Terrain;
using System.Numerics;

namespace RCT3D.Render;

internal static class RenderRegionLayout
{
    public const int RegionSizeInTiles = 8;


    public static int GetRegionCount(int tileCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tileCount);
        return tileCount == 0 ? 0 : 1 + (tileCount - 1) / RegionSizeInTiles;
    }

    public static IEnumerable<RenderRegionCoordinate> Enumerate(int mapWidth, int mapHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(mapWidth);
        ArgumentOutOfRangeException.ThrowIfNegative(mapHeight);

        var regionCountX = GetRegionCount(mapWidth);
        var regionCountY = GetRegionCount(mapHeight);
        for (var regionY = 0; regionY < regionCountY; regionY++)
        for (var regionX = 0; regionX < regionCountX; regionX++)
            yield return new RenderRegionCoordinate(regionX, regionY);
    }

    public static RenderRegionTileBounds GetTileBounds(RenderRegionCoordinate region, int mapWidth, int mapHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(mapWidth);
        ArgumentOutOfRangeException.ThrowIfNegative(mapHeight);

        if ((uint)region.X >= (uint)GetRegionCount(mapWidth) || (uint)region.Y >= (uint)GetRegionCount(mapHeight))
            throw new ArgumentOutOfRangeException(nameof(region));

        var tileX = region.X * RegionSizeInTiles;
        var tileY = region.Y * RegionSizeInTiles;

        return new RenderRegionTileBounds(
            tileX,
            tileY,
            Math.Min(RegionSizeInTiles, mapWidth - tileX),
            Math.Min(RegionSizeInTiles, mapHeight - tileY));
    }
}

internal readonly record struct RenderRegionCoordinate(int X, int Y);

internal readonly record struct RenderRegionTileBounds(int TileX, int TileY, int Width, int Height);

internal sealed class ParkRenderRegion(RenderRegionCoordinate coordinate)
{
    private bool hasStaticBounds;
    private bool hasDynamicBounds;
    private AxisAlignedBounds staticBounds;
    private AxisAlignedBounds dynamicBounds;

    public RenderRegionCoordinate Coordinate { get; } = coordinate;
    public AxisAlignedBounds Bounds => hasStaticBounds
        ? hasDynamicBounds ? staticBounds.Encapsulate(dynamicBounds) : staticBounds
        : dynamicBounds;
    public AxisAlignedBounds StaticBounds => staticBounds;
    public bool HasStaticBounds => hasStaticBounds;
    public bool HasBounds => hasStaticBounds || hasDynamicBounds;
    public bool HasDynamicBounds => hasDynamicBounds;
    public bool CameraVisible { get; set; }
    public bool ShadowVisible { get; set; }
    public bool WeatherVisible { get; set; }
    public uint ShadowVisibilityMask { get; set; }
    public bool VehicleInstancesVisible { get; set; }
    public bool RidesInRange { get; set; }
    public bool RideVehiclesInRange { get; set; }
    public bool SupportsInRange { get; set; }
    public bool SceneryInRange { get; set; }

    public RenderRegionIndexRange? Terrain { get; set; }
    public RenderRegionIndexRange? Water { get; set; }
    public RenderRegionIndexRange? TrackWater { get; set; }
    public RenderRegionIndexRange? Paths { get; set; }
    public RenderRegionIndexRange? PathSurfaces { get; set; }
    public RenderRegionIndexRange? PathSupports { get; set; }
    public RenderRegionIndexRange? PathRailings { get; set; }
    public RenderRegionIndexRange?[] Tracks { get; set; } = [];
    public int TrackLod { get; set; }
    public RenderRegionIndexRange? SelectedTrackRange {
        get {
            if ((uint)TrackLod < (uint)Tracks.Length && Tracks[TrackLod] is { IsEmpty: false } selected)
                return selected;

            for (var distance = 1; distance < Tracks.Length; distance++) {
                var lower = TrackLod - distance;
                if (lower >= 0 && lower < Tracks.Length && Tracks[lower] is { IsEmpty: false } finer)
                    return finer;
                var higher = TrackLod + distance;
                if (higher >= 0 && higher < Tracks.Length && Tracks[higher] is { IsEmpty: false } coarser)
                    return coarser;
            }

            return null;
        }
    }
    public RenderRegionIndexRange? VehiclePaths { get; set; }
    public RenderRegionIndexRange?[] RideSupports { get; set; } = [];
    public RenderRegionIndexRange? SelectedRideSupportRange {
        get {
            if ((uint)TrackLod < (uint)RideSupports.Length && RideSupports[TrackLod] is { IsEmpty: false } selected)
                return selected;

            for (var distance = 1; distance < RideSupports.Length; distance++) {
                var lower = TrackLod - distance;
                if (lower >= 0 && lower < RideSupports.Length && RideSupports[lower] is { IsEmpty: false } finer)
                    return finer;
                var higher = TrackLod + distance;
                if (higher >= 0 && higher < RideSupports.Length && RideSupports[higher] is { IsEmpty: false } coarser)
                    return coarser;
            }

            return null;
        }
    }
    public RenderRegionIndexRange? RideEntrances { get; set; }
    public ModelRegionRange? Vegetation { get; set; }
    public List<RenderRegionModelBatch> RideEntranceModels { get; } = new();
    public List<RenderRegionModelBatch> PathAccessories { get; } = new();
    public List<RenderRegionModelBatch> Trees { get; } = new();
    public List<RenderRegionModelBatch> SmallScenery { get; } = new();
    public List<RenderRegionModelBatch> Walls { get; } = new();
    public List<RenderRegionModelBatch> TranslucentScenery { get; } = new();
    public List<RenderRegionModelBatch> Vehicles { get; } = new();

    public void IncludeStaticBounds(AxisAlignedBounds bounds)
    {
        staticBounds = hasStaticBounds ? staticBounds.Encapsulate(bounds) : bounds;
        hasStaticBounds = true;
    }

    public void ClearDynamicContents()
    {
        dynamicBounds = default;
        hasDynamicBounds = false;
        Vehicles.Clear();
    }

    public void IncludeDynamicBounds(AxisAlignedBounds bounds)
    {
        dynamicBounds = hasDynamicBounds ? dynamicBounds.Encapsulate(bounds) : bounds;
        hasDynamicBounds = true;
    }
}

internal readonly record struct RenderRegionModelBatch(ModelGraphicsResources Resources, ModelRegionRange Batch);

internal readonly record struct ModelRegionRange(
    RenderRegionCoordinate Region, AxisAlignedBounds Bounds, uint FirstInstance, uint InstanceCount);

internal readonly record struct AxisAlignedBounds
{
    public Vector3 Min { get; }
    public Vector3 Max { get; }

    public Vector3 Center => Min + (Max - Min) * 0.5f;


    public AxisAlignedBounds(Vector3 min, Vector3 max)
    {
        if (min.X > max.X || min.Y > max.Y || min.Z > max.Z)
            throw new ArgumentException("Bounds minimum must not exceed bounds maximum.");

        Min = min;
        Max = max;
    }

    public AxisAlignedBounds Encapsulate(Vector3 point) => new(Vector3.Min(Min, point), Vector3.Max(Max, point));

    public AxisAlignedBounds Encapsulate(AxisAlignedBounds other) =>
        new(Vector3.Min(Min, other.Min), Vector3.Max(Max, other.Max));
}

internal readonly record struct RenderRegionIndexRange(
    RenderRegionCoordinate Region,
    AxisAlignedBounds Bounds,
    uint FirstIndex,
    uint IndexCount)
{
    public bool IsEmpty => IndexCount == 0;
}

internal static class RenderRegionMeshRanges
{
    public static RenderRegionIndexRange Create(
        RenderRegionCoordinate region,
        List<Vector3> vertices,
        List<uint> indices,
        int firstVertex,
        int firstIndex)
    {
        if (firstVertex < 0 || firstVertex >= vertices.Count)
            throw new ArgumentOutOfRangeException(nameof(firstVertex));

        if (firstIndex < 0 || firstIndex >= indices.Count)
            throw new ArgumentOutOfRangeException(nameof(firstIndex));

        var bounds = new AxisAlignedBounds(vertices[firstVertex], vertices[firstVertex]);
        for (var i = firstVertex + 1; i < vertices.Count; i++)
            bounds = bounds.Encapsulate(vertices[i]);

        return new RenderRegionIndexRange(
            region,
            bounds,
            checked((uint)firstIndex),
            checked((uint)(indices.Count - firstIndex)));
    }

    public static RenderRegionIndexRange Create(
        RenderRegionCoordinate region,
        List<TerrainVertex> vertices,
        List<uint> indices,
        int firstVertex,
        int firstIndex)
    {
        if (firstVertex < 0 || firstVertex >= vertices.Count)
            throw new ArgumentOutOfRangeException(nameof(firstVertex));

        if (firstIndex < 0 || firstIndex >= indices.Count)
            throw new ArgumentOutOfRangeException(nameof(firstIndex));

        var bounds = new AxisAlignedBounds(vertices[firstVertex].Position, vertices[firstVertex].Position);
        for (var i = firstVertex + 1; i < vertices.Count; i++)
            bounds = bounds.Encapsulate(vertices[i].Position);

        return new RenderRegionIndexRange(
            region,
            bounds,
            checked((uint)firstIndex),
            checked((uint)(indices.Count - firstIndex)));
    }

    public static RenderRegionIndexRange Create(
        RenderRegionCoordinate region,
        List<PathStructureVertex> vertices,
        List<uint> indices,
        int firstVertex,
        int firstIndex)
    {
        if (firstVertex < 0 || firstVertex >= vertices.Count)
            throw new ArgumentOutOfRangeException(nameof(firstVertex));

        if (firstIndex < 0 || firstIndex >= indices.Count)
            throw new ArgumentOutOfRangeException(nameof(firstIndex));

        var bounds = new AxisAlignedBounds(vertices[firstVertex].Position, vertices[firstVertex].Position);
        for (var i = firstVertex + 1; i < vertices.Count; i++)
            bounds = bounds.Encapsulate(vertices[i].Position);

        return new RenderRegionIndexRange(
            region,
            bounds,
            checked((uint)firstIndex),
            checked((uint)(indices.Count - firstIndex)));
    }

    public static RenderRegionIndexRange Create(
        RenderRegionCoordinate region,
        List<WaterVertex> vertices,
        List<uint> indices,
        int firstVertex,
        int firstIndex)
    {
        if (firstVertex < 0 || firstVertex >= vertices.Count)
            throw new ArgumentOutOfRangeException(nameof(firstVertex));

        if (firstIndex < 0 || firstIndex >= indices.Count)
            throw new ArgumentOutOfRangeException(nameof(firstIndex));

        var bounds = new AxisAlignedBounds(vertices[firstVertex].Position, vertices[firstVertex].Position);
        for (var i = firstVertex + 1; i < vertices.Count; i++)
            bounds = bounds.Encapsulate(vertices[i].Position);

        return new RenderRegionIndexRange(
            region,
            bounds,
            checked((uint)firstIndex),
            checked((uint)(indices.Count - firstIndex)));
    }

    public static RenderRegionIndexRange Create(
        RenderRegionCoordinate region,
        List<TrackVertex> vertices,
        List<uint> indices,
        int firstVertex,
        int firstIndex)
    {
        if (firstVertex < 0 || firstVertex >= vertices.Count)
            throw new ArgumentOutOfRangeException(nameof(firstVertex));

        if (firstIndex < 0 || firstIndex >= indices.Count)
            throw new ArgumentOutOfRangeException(nameof(firstIndex));

        var bounds = new AxisAlignedBounds(vertices[firstVertex].Position, vertices[firstVertex].Position);
        for (var i = firstVertex + 1; i < vertices.Count; i++)
            bounds = bounds.Encapsulate(vertices[i].Position);

        return new RenderRegionIndexRange(
            region,
            bounds,
            checked((uint)firstIndex),
            checked((uint)(indices.Count - firstIndex)));
    }
}
