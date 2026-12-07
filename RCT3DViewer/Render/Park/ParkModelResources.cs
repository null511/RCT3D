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
    private readonly List<ModelGraphicsResources> boundaryFenceGraphicsResources = new();
    private readonly List<ModelGraphicsResources> rideEntranceModelResources = new();
    
    private bool isDisposed;
    private bool areParkModelsDisposed;
    private bool isTextureHeapDisposed;

    public ModelTextureHeap? ModelTextureHeap { get; private set; } = new(shared.DeviceContext!, shared.CommandPool);
    public IReadOnlyList<(VehicleRenderer.ModelBatch Batch, ModelGraphicsResources[] Resources)> VehicleGraphicsResources => vehicleGraphicsResources;
    public IReadOnlyList<(PathAccessoryBatch Batch, ModelGraphicsResources Resources)> PathAccessoryGraphicsResources => pathAccessoryGraphicsResources;
    public IReadOnlyList<(TreeSceneryBatch Batch, ModelGraphicsResources Resources)> TreeSceneryGraphicsResources => treeSceneryGraphicsResources;
    public IReadOnlyList<ModelGraphicsResources> BoundaryFenceGraphicsResources => boundaryFenceGraphicsResources;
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

                var resources = new ModelGraphicsResources(shared.DeviceContext!, targets.DeferredTargets!.GBufferRenderPass,
                    targets.UniformBufferResources!.DescriptorSetLayout, mesh.Material, ModelTextureHeap!, isVehicle: true,
                    instanceBufferCount: VulkanRenderResources.MaxFramesInFlight);

                modelResources[i] = resources;
                resources.CreatePipeline();
                resources.CreateTextureResources(shared.CommandPool);
                resources.UploadMesh(mesh);
            }

            vehicleGraphicsResources.Add((batch, modelResources));
        }
        catch (Exception initializationFailure) {
            try {
                Cleanup.Aggregate(o => {
                    foreach (var resources in modelResources)
                        o.Run(() => resources.Dispose());
                });
            }
            catch (Exception cleanupFailure) {
                throw new AggregateException("Vehicle model initialization and cleanup failed.", initializationFailure, cleanupFailure);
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
            });
        }
        finally {
            vehicleGraphicsResources.Clear();
        }
    }

    public void UploadParkModels(
        VehicleModel[] vehicles,
        VehicleRenderer vehicleRenderer,
        PathAccessoryBatch[] accessories,
        RideEntranceModelBatch[] entrances,
        TreeSceneryBatch[] trees,
        BoundaryFenceBatch[] fences)
    {
        foreach (var model in vehicles)
            CreateVehicleResources(vehicleRenderer.AddModel(model));

        foreach (var batch in accessories)
            AddModel(pathAccessoryGraphicsResources, batch, batch.Mesh, batch.Material, batch.Regions, createWireframePipeline: false);

        foreach (var batch in entrances)
            AddModel(rideEntranceModelResources, batch.Mesh, batch.Mesh.Material, batch.Regions, createWireframePipeline: true);

        if (trees.Length > 0 && shared.DeviceContext!.SupportsMultiDrawIndirect
            && shared.DeviceContext.SupportsIndirectFirstInstance && shared.DeviceContext.SupportsPathTextureNonUniformIndexing) {
            VegetationGraphicsResources = new VegetationGraphicsResources(shared.DeviceContext,
                targets.DeferredTargets!.GBufferRenderPass, targets.UniformBufferResources!.DescriptorSetLayout,
                ModelTextureHeap!, trees);
        }
        else {
            foreach (var batch in trees)
                AddModel(treeSceneryGraphicsResources, batch, batch.Mesh, batch.Material, batch.Regions, createWireframePipeline: true);
        }

        foreach (var batch in fences)
            AddModel(boundaryFenceGraphicsResources, batch.Mesh, batch.Mesh.Material, batch.Regions, createWireframePipeline: true);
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
        ImportedModelMaterial material, ModelRegionBatch[] regions, bool createWireframePipeline)
    {
        var modelResources = CreateModel(mesh, material, regions, createWireframePipeline);
        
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
        ModelRegionBatch[] regions, bool createWireframePipeline)
    {
        var modelResources = new ModelGraphicsResources(shared.DeviceContext!, targets.DeferredTargets!.GBufferRenderPass,
            targets.UniformBufferResources!.DescriptorSetLayout, material, ModelTextureHeap!, createWireframePipeline: createWireframePipeline);
        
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

    private void DisposeBoundaryFences() => DisposeModels(boundaryFenceGraphicsResources);

    private void DisposeRideEntranceModels() => DisposeModels(rideEntranceModelResources);

    public void ClearParkModels(VehicleRenderer vehicleRenderer)
    {
        Cleanup.Aggregate(o => o
            .Run(DisposePathAccessories)
            .Run(DisposeTreeScenery)
            .Run(DisposeBoundaryFences)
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
            .Run(DisposeBoundaryFences)
            .Run(DisposeRideEntranceModels)
            .Run(DisposeVehicleResources));
    }

    public void DisposeTextureHeap()
    {
        if (isTextureHeapDisposed) return;
        isTextureHeapDisposed = true;

        var heap = ModelTextureHeap;
        ModelTextureHeap = null;
        heap?.Dispose();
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
