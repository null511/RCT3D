using RCT3D.Interop.Models;
using RCT3D.Render.Paths;
using System.Numerics;
using RCT3D.Render.Lighting;

namespace RCT3D.Render.Rides.Vehicle;

internal sealed class VehicleRenderer
{
    private readonly Dictionary<RideVehicleCarDefinition, ModelBatch> models = new();
    private readonly Dictionary<RenderRegionCoordinate, AxisAlignedBounds> regions = new();
    private readonly Dictionary<ushort, VehicleTransformHistory> previousTransforms = new();
    private readonly Dictionary<ushort, VehicleTransformHistory> submittedTransforms = new();

    private bool motionHistoryTaaEnabled;
    private readonly List<PointLight> lights = new();

    public IReadOnlyList<PointLight> Lights => lights;
    public IReadOnlyDictionary<RenderRegionCoordinate, AxisAlignedBounds> Regions => regions;
    public bool HasModel(RideVehicleCarDefinition definition) => models.ContainsKey(definition);


    public ModelBatch AddModel(VehicleModel model)
    {
        var batch = new ModelBatch(model, this);
        models.Add(model.Definition, batch);
        return batch;
    }

    public void BeginMotionFrame(bool taaEnabled)
    {
        if (motionHistoryTaaEnabled != taaEnabled)
            ClearMotionHistory();

        motionHistoryTaaEnabled = taaEnabled;
        submittedTransforms.Clear();
    }

    public void CommitMotionFrame()
    {
        previousTransforms.Clear();
        if (!motionHistoryTaaEnabled) return;

        foreach (var (entityId, transform) in submittedTransforms)
            previousTransforms.Add(entityId, transform);
    }

    public void ClearMotionHistory()
    {
        previousTransforms.Clear();
        submittedTransforms.Clear();
    }

    private bool TryGetPreviousTransform(VehiclePose pose, out Matrix4x4 transform)
    {
        if (previousTransforms.TryGetValue(pose.EntityId, out var previous)
            && previous.RideId == pose.RideId && previous.Definition == pose.Definition
            && previous.IsReversed == pose.IsReversed) {
            transform = previous.Transform;
            return true;
        }

        transform = default;
        return false;
    }

    private void StageSubmittedTransform(VehiclePose pose, Matrix4x4 transform) =>
        submittedTransforms[pose.EntityId] = new VehicleTransformHistory(pose.RideId, pose.Definition, pose.IsReversed, transform);

    public void PrepareRegions(Dictionary<ushort, VehiclePose> poses, int mapWidth, int mapHeight)
    {
        regions.Clear();
        lights.Clear();

        foreach (var model in models.Values)
            model.ClearInstances();

        foreach (var pose in poses.Values) {
            if (!pose.IsVisible || !models.TryGetValue(pose.Definition, out var model)) continue;

            var transform = model.GetTransform(pose);

            foreach (var light in pose.Definition.Lights)
                lights.Add(new PointLight(Vector3.Transform(light.Offset, transform), light.Color, light.Range));

            var tileX = (int)MathF.Floor(pose.Position.X / WorldUnits.TileSize);
            var tileY = (int)MathF.Floor(pose.Position.Z / WorldUnits.TileSize);
            if ((uint)tileX >= (uint)mapWidth || (uint)tileY >= (uint)mapHeight) continue;

            var coordinate = new RenderRegionCoordinate(
                tileX / RenderRegionLayout.RegionSizeInTiles, tileY / RenderRegionLayout.RegionSizeInTiles);

            var min = model.Model.Data.BoundsMin;
            var max = model.Model.Data.BoundsMax;
            var first = Vector3.Transform(min, transform);
            var bounds = new AxisAlignedBounds(first, first);

            for (var corner = 1; corner < 8; corner++) {
                var point = new Vector3(
                    (corner & 1) == 0 ? min.X : max.X,
                    (corner & 2) == 0 ? min.Y : max.Y,
                    (corner & 4) == 0 ? min.Z : max.Z);

                bounds = bounds.Encapsulate(Vector3.Transform(point, transform));
            }

            model.AddPose(coordinate, pose, bounds);
            regions[coordinate] = regions.TryGetValue(coordinate, out var previous) ? previous.Encapsulate(bounds) : bounds;
        }
    }

    public void ClearInstances()
    {
        regions.Clear();
        lights.Clear();
        foreach (var model in models.Values)
            model.ClearInstances();
    }

    public void Clear()
    {
        ClearInstances();
        ClearMotionHistory();
        models.Clear();
    }

    private readonly record struct VehicleTransformHistory(
        ushort RideId, RideVehicleCarDefinition Definition, bool IsReversed, Matrix4x4 Transform);

    public sealed class ModelBatch(VehicleModel model, VehicleRenderer owner)
    {
        private readonly Dictionary<RenderRegionCoordinate, RegionBuilder> regions = new();
        private readonly List<RegionBuilder> activeRegions = new();

        private ModelInstance[] instances = [];
        private ModelRegionRange[] regionBatches = [];
        private int instanceCount;
        private int regionBatchCount;

        public VehicleModel Model { get; } = model;
        public ReadOnlySpan<ModelInstance> Instances => instances.AsSpan(0, instanceCount);
        public ReadOnlySpan<ModelRegionRange> RegionBatches => regionBatches.AsSpan(0, regionBatchCount);

        public Matrix4x4 GetTransform(VehiclePose pose) =>
            pose.ModelRotation * Matrix4x4.CreateTranslation(pose.Position);

        public void AddPose(RenderRegionCoordinate coordinate, VehiclePose pose, AxisAlignedBounds bounds)
        {
            if (!regions.TryGetValue(coordinate, out var region)) {
                region = new RegionBuilder(coordinate);
                regions.Add(coordinate, region);
            }

            if (region.Poses.Count == 0) activeRegions.Add(region);
            region.Bounds = region.Poses.Count == 0 ? bounds : region.Bounds.Encapsulate(bounds);
            region.Poses.Add(pose);
        }

        public void BuildInstances(Dictionary<RenderRegionCoordinate, ParkRenderRegion> renderRegions, ReadOnlySpan<RctPaletteEntry> palette)
        {
            instanceCount = 0;
            regionBatchCount = 0;
            foreach (var region in activeRegions) {
                if (!renderRegions[region.Coordinate].VehicleInstancesVisible) continue;
                instanceCount = checked(instanceCount + region.Poses.Count);
                regionBatchCount++;
            }

            if (instances.Length < instanceCount)
                Array.Resize(ref instances, Math.Max(instanceCount, instances.Length * 2));

            if (regionBatches.Length < regionBatchCount)
                Array.Resize(ref regionBatches, Math.Max(regionBatchCount, regionBatches.Length * 2));

            var firstInstance = 0;
            var batchIndex = 0;
            foreach (var region in activeRegions) {
                if (!renderRegions[region.Coordinate].VehicleInstancesVisible) continue;

                regionBatches[batchIndex++] = new ModelRegionRange(
                    region.Coordinate, region.Bounds, (uint)firstInstance, (uint)region.Poses.Count);

                var renderRegion = renderRegions[region.Coordinate];
                foreach (var pose in region.Poses) {
                    var bodyColor = palette[pose.BodyPaletteIndex];
                    var trimColor = palette[pose.TrimPaletteIndex];
                    var tertiaryColor = palette[pose.TertiaryPaletteIndex];
                    var transform = GetTransform(pose);
                    var previousTransform = transform;
                    var hasPreviousTransform = owner.motionHistoryTaaEnabled
                        && owner.TryGetPreviousTransform(pose, out previousTransform);

                    instances[firstInstance++] = new ModelInstance(transform) {
                        PreviousTransform = previousTransform,
                        MotionHistoryValid = hasPreviousTransform ? 1.0f : 0.0f,
                        ColorBody = ModelInstance.PackUnorm4x8(new Vector4(bodyColor.Red / 255.0f, bodyColor.Green / 255.0f, bodyColor.Blue / 255.0f, 1.0f)),
                        ColorTrim = ModelInstance.PackUnorm4x8(new Vector4(trimColor.Red / 255.0f, trimColor.Green / 255.0f, trimColor.Blue / 255.0f, 1.0f)),
                        ColorTertiary = ModelInstance.PackUnorm4x8(new Vector4(tertiaryColor.Red / 255.0f, tertiaryColor.Green / 255.0f, tertiaryColor.Blue / 255.0f, 1.0f))
                    };

                    if (owner.motionHistoryTaaEnabled && renderRegion is { CameraVisible: true, RideVehiclesInRange: true })
                        owner.StageSubmittedTransform(pose, transform);
                }
            }
        }

        public void ClearInstances()
        {
            foreach (var region in activeRegions)
                region.Poses.Clear();

            activeRegions.Clear();
            instanceCount = 0;
            regionBatchCount = 0;
        }

        private sealed class RegionBuilder(RenderRegionCoordinate coordinate)
        {
            public RenderRegionCoordinate Coordinate { get; } = coordinate;
            public AxisAlignedBounds Bounds { get; set; }
            public List<VehiclePose> Poses { get; } = new();
        }
    }
}
