using RCT3D.Loading;
using RCT3D.Render.Paths;
using RCT3D.Render.Rides.Entrances;
using RCT3D.Render.Rides.Vehicle;
using RCT3D.Render.Scenery;

namespace RCT3D.Render.Park;

internal sealed class ParkModelResources(VulkanRenderResources shared, ParkRenderTargetResources targets)
    : IDisposable
{
    private readonly List<(VehicleRenderer.ModelBatch Batch, ModelGraphicsResources[] Resources)> vehicleGraphicsResources = new();
    private readonly List<(PathAccessoryBatch Batch, ModelGraphicsResources Resources)> pathAccessoryGraphicsResources = new();
    private readonly List<(TreeSceneryBatch Batch, ModelGraphicsResources Resources)> treeSceneryGraphicsResources = new();
    private readonly List<ModelGraphicsResources> smallSceneryGraphicsResources = new();
    private readonly List<ModelGraphicsResources> wallGraphicsResources = new();
    private readonly List<ModelGraphicsResources> translucentSceneryGraphicsResources = new();
    private readonly List<ModelGraphicsResources> rideEntranceModelResources = new();
    private readonly List<ModelGraphicsResources> pendingVehicleMeshes = new();

    private bool isDisposed;
    private bool areParkModelsDisposed;
    private bool isTextureHeapDisposed;

    public ModelTextureHeap? ModelTextureHeap { get; private set; } = shared.ModelTextureHeap;
    public IReadOnlyList<(VehicleRenderer.ModelBatch Batch, ModelGraphicsResources[] Resources)> VehicleGraphicsResources => vehicleGraphicsResources;
    public IReadOnlyList<(PathAccessoryBatch Batch, ModelGraphicsResources Resources)> PathAccessoryGraphicsResources => pathAccessoryGraphicsResources;
    public IReadOnlyList<(TreeSceneryBatch Batch, ModelGraphicsResources Resources)> TreeSceneryGraphicsResources => treeSceneryGraphicsResources;
    public IReadOnlyList<ModelGraphicsResources> SmallSceneryGraphicsResources => smallSceneryGraphicsResources;
    public IReadOnlyList<ModelGraphicsResources> WallGraphicsResources => wallGraphicsResources;
    public IReadOnlyList<ModelGraphicsResources> TranslucentSceneryGraphicsResources => translucentSceneryGraphicsResources;
    public IReadOnlyList<ModelGraphicsResources> RideEntranceModelResources => rideEntranceModelResources;
    public VegetationGraphicsResources? VegetationGraphicsResources { get; private set; }


    public void SetParkTextureStartIndex() => ModelTextureHeap!.SetParkTextureStartIndex();

    public void CreateVehicleResources(VehicleRenderer.ModelBatch batch)
    {
        var meshes = batch.Model.Data.Meshes;
        var modelResources = new ModelGraphicsResources[meshes.Length];

        try {
            for (var i = 0; i < meshes.Length; i++) {
                var mesh = meshes[i];

                modelResources[i] = CreateVehicleMesh(mesh);
            }

            vehicleGraphicsResources.Add((batch, modelResources));
        }
        catch (Exception initializationFailure) {
            try {
                Cleanup.Aggregate(o => {
                    foreach (var resources in modelResources)
                        o.Run(() => resources?.Dispose());
                });
            }
            catch (Exception cleanupFailure) {
                throw new AggregateException("Vehicle model initialization and cleanup failed.", initializationFailure, cleanupFailure);
            }

            throw;
        }
    }

    private ModelGraphicsResources CreateVehicleMesh(ImportedModelMesh mesh)
    {
        var resources = new ModelGraphicsResources(shared.DeviceContext!, targets.DeferredTargets!.GBufferRenderPass,
            targets.UniformBufferResources!.DescriptorSetLayout, mesh.Material, ModelTextureHeap!, isVehicle: true,
            instanceBufferCount: VulkanRenderResources.MaxFramesInFlight);
        try {
            resources.CreatePipeline();
            resources.CreateTextureResources(shared.CommandPool);
            resources.UploadMesh(mesh);
            return resources;
        }
        catch (Exception initializationFailure) {
            try {
                resources.Dispose();
            }
            catch (Exception cleanupFailure) {
                throw new AggregateException("Vehicle mesh initialization and cleanup failed.", initializationFailure, cleanupFailure);
            }
            throw;
        }
    }

    public void DisposeVehicleResources()
    {
        try {
            Cleanup.Aggregate(o => {
                foreach (var (_, meshes) in vehicleGraphicsResources)
                    foreach (var resources in meshes)
                        o.Run(resources.Dispose);
                foreach (var resources in pendingVehicleMeshes)
                    o.Run(resources.Dispose);
            });
        }
        finally {
            vehicleGraphicsResources.Clear();
            pendingVehicleMeshes.Clear();
        }
    }

    public IEnumerable<ParkLoadStep> GetUploadSteps(
        VehicleModel[] vehicles,
        VehicleRenderer vehicleRenderer,
        PathAccessoryBatch[] accessories,
        RideEntranceModelBatch[] entrances,
        TreeSceneryBatch[] trees,
        SmallSceneryBatch[] smallScenery,
        WallModelBatch[] walls)
    {
        foreach (var model in vehicles) {
            pendingVehicleMeshes.EnsureCapacity(model.Data.Meshes.Length);
            foreach (var mesh in model.Data.Meshes)
                yield return new("Uploading vehicle models...", () => pendingVehicleMeshes.Add(CreateVehicleMesh(mesh)));
            yield return new("Uploading vehicle models...", () => {
                vehicleGraphicsResources.Add((vehicleRenderer.AddModel(model), pendingVehicleMeshes.ToArray()));
                pendingVehicleMeshes.Clear();
            });
        }

        foreach (var batch in accessories)
            yield return new("Uploading path accessories...", () =>
                AddModel(pathAccessoryGraphicsResources, batch, batch.Mesh, batch.Material, batch.Regions, createWireframePipeline: false));

        foreach (var batch in entrances)
            yield return new("Uploading station and stall models...", () =>
                AddModel(rideEntranceModelResources, batch.Mesh, batch.Mesh.Material, batch.Regions, createWireframePipeline: true));

        if (trees.Length > 0 && shared.DeviceContext!.SupportsMultiDrawIndirect
            && shared.DeviceContext.SupportsIndirectFirstInstance && shared.DeviceContext.SupportsPathTextureNonUniformIndexing) {
            yield return new("Uploading batched vegetation...", () =>
                VegetationGraphicsResources = new VegetationGraphicsResources(shared.DeviceContext,
                    targets.DeferredTargets!.GBufferRenderPass, targets.UniformBufferResources!.DescriptorSetLayout,
                    ModelTextureHeap!, trees));
        }
        else {
            foreach (var batch in trees)
                yield return new("Uploading vegetation models...", () =>
                    AddModel(treeSceneryGraphicsResources, batch, batch.Mesh, batch.Material, batch.Regions, createWireframePipeline: true));
        }

        foreach (var batch in smallScenery)
            yield return new("Uploading small scenery models...", () => {
                var translucent = batch.Layer == SceneryRenderLayer.Translucent;
                AddModel(translucent ? translucentSceneryGraphicsResources : smallSceneryGraphicsResources,
                    batch.Mesh, batch.Mesh.Material, batch.Regions, createWireframePipeline: true, isTranslucent: translucent);
            });

        foreach (var batch in walls)
            yield return new("Uploading walls and boundary fences...", () => {
                var translucent = batch.Layer == SceneryRenderLayer.Translucent;
                AddModel(translucent ? translucentSceneryGraphicsResources : wallGraphicsResources,
                    batch.Mesh, batch.Mesh.Material, batch.Regions, createWireframePipeline: true, isTranslucent: translucent);
            });
    }

    private void AddModel<T>(List<(T Batch, ModelGraphicsResources Resources)> collection, T batch,
        ImportedModelMesh mesh, ImportedModelMaterial material, ModelRegionBatch[] regions, bool createWireframePipeline)
    {
        var modelResources = CreateModel(mesh, material, regions, createWireframePipeline);
        
        try {
            collection.Add((batch, modelResources));
        }
        catch (Exception initializationFailure) {
            try {
                modelResources.Dispose();
            }
            catch (Exception cleanupFailure) {
                throw new AggregateException("Model registration and cleanup failed.", initializationFailure, cleanupFailure);
            }

            throw;
        }
    }

    private void AddModel(List<ModelGraphicsResources> collection, ImportedModelMesh mesh,
        ImportedModelMaterial material, ModelRegionBatch[] regions, bool createWireframePipeline, bool isTranslucent = false)
    {
        var modelResources = CreateModel(mesh, material, regions, createWireframePipeline, isTranslucent);

        try {
            collection.Add(modelResources);
        }
        catch (Exception initializationFailure) {
            try {
                modelResources.Dispose();
            }
            catch (Exception cleanupFailure) {
                throw new AggregateException("Model registration and cleanup failed.", initializationFailure, cleanupFailure);
            }

            throw;
        }
    }

    private ModelGraphicsResources CreateModel(ImportedModelMesh mesh, ImportedModelMaterial material,
        ModelRegionBatch[] regions, bool createWireframePipeline, bool isTranslucent = false)
    {
        var renderPass = isTranslucent ? targets.DeferredTargets!.WaterRenderPass : targets.DeferredTargets!.GBufferRenderPass;
        var modelResources = new ModelGraphicsResources(shared.DeviceContext!, renderPass,
            targets.UniformBufferResources!.DescriptorSetLayout, material, ModelTextureHeap!,
            createWireframePipeline: createWireframePipeline, isTranslucent: isTranslucent);

        try {
            modelResources.CreatePipeline();
            modelResources.CreateTextureResources(shared.CommandPool);
            modelResources.UploadMesh(mesh);
            modelResources.UploadInstances(regions);
            return modelResources;
        }
        catch (Exception initializationFailure) {
            try {
                modelResources.Dispose();
            }
            catch (Exception cleanupFailure) {
                throw new AggregateException("Model initialization and cleanup failed.", initializationFailure, cleanupFailure);
            }

            throw;
        }
    }

    private void DisposePathAccessories() => DisposeModels(pathAccessoryGraphicsResources);

    private void DisposeTreeScenery()
    {
        var vegetation = VegetationGraphicsResources;
        VegetationGraphicsResources = null;

        Cleanup.Aggregate(o => o
            .Run(() => DisposeModels(treeSceneryGraphicsResources))
            .Run(() => vegetation?.Dispose()));
    }

    private void DisposeSmallScenery() => DisposeModels(smallSceneryGraphicsResources);

    private void DisposeWalls() => DisposeModels(wallGraphicsResources);

    private void DisposeTranslucentScenery() => DisposeModels(translucentSceneryGraphicsResources);

    private void DisposeRideEntranceModels() => DisposeModels(rideEntranceModelResources);

    public void ClearParkModels(VehicleRenderer vehicleRenderer)
    {
        Cleanup.Aggregate(o => o
            .Run(DisposePathAccessories)
            .Run(DisposeTreeScenery)
            .Run(DisposeSmallScenery)
            .Run(DisposeWalls)
            .Run(DisposeTranslucentScenery)
            .Run(DisposeRideEntranceModels)
            .Run(DisposeVehicleResources)
            .Run(vehicleRenderer.Clear));

        ModelTextureHeap!.ResetParkTextures();
    }

    public void DisposeParkModels()
    {
        if (areParkModelsDisposed) return;
        areParkModelsDisposed = true;

        Cleanup.Aggregate(o => o
            .Run(DisposePathAccessories)
            .Run(DisposeTreeScenery)
            .Run(DisposeSmallScenery)
            .Run(DisposeWalls)
            .Run(DisposeTranslucentScenery)
            .Run(DisposeRideEntranceModels)
            .Run(DisposeVehicleResources));
    }

    public void DisposeTextureHeap()
    {
        if (isTextureHeapDisposed) return;
        isTextureHeapDisposed = true;

        var heap = ModelTextureHeap;
        ModelTextureHeap = null;
        heap?.ResetParkTextures();
    }

    private static void DisposeModels<T>(List<(T Batch, ModelGraphicsResources Resources)> models)
    {
        try {
            Cleanup.Aggregate(o => {
                foreach (var (_, resources) in models)
                    o.Run(resources.Dispose);
            });
        }
        finally {
            models.Clear();
        }
    }

    private static void DisposeModels(List<ModelGraphicsResources> models)
    {
        try {
            Cleanup.Aggregate(o => {
                foreach (var resources in models)
                    o.Run(resources.Dispose);
            });
        }
        finally {
            models.Clear();
        }
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;

        Cleanup.Aggregate(o => o
            .Run(DisposeParkModels)
            .Run(DisposeTextureHeap));
    }
}
