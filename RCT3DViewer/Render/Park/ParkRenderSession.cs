using RCT3D.Loading;

namespace RCT3D.Render.Park;

internal sealed class ParkRenderSession : IDisposable
{
    private readonly VulkanRenderResources shared;
    private readonly ParkLoadWork initialization;
    private bool resizePending;
    private bool isDisposed;
    private ParkRenderTargetResources? targets;
    private ParkGeometryResources? geometry;
    private ParkModelResources? models;

    public ParkRenderTargetResources Targets => targets ?? throw new InvalidOperationException("Park targets are not initialized.");
    public ParkGeometryResources Geometry => geometry ?? throw new InvalidOperationException("Park geometry is not initialized.");
    public ParkModelResources Models => models ?? throw new InvalidOperationException("Park models are not initialized.");

    public ParkRenderSession(VulkanRenderResources shared, ParkStartupData startup, ParkLoadProgress progress)
    {
        this.shared = shared;
        initialization = new ParkLoadWork(progress, ParkLoadPhase.Renderer, [
            new("Creating park render targets...", () => targets = new ParkRenderTargetResources(shared, startup.GraphicsOptions)),
            new("Creating park geometry buffers...", () => geometry = new ParkGeometryResources(shared,
                startup.TerrainMaterials, startup.PathMaterials, startup.PathAccessoryAssets, startup.TreeSceneryAssets, startup.WallSceneryAssets,
                startup.SmallSceneryAssets, startup.StallAssets)),
            new("Creating frame resources...", () => Targets.InitializeFrameResources()),
            new("Preparing weather rendering...", () => Targets.InitializeWeatherResources()),
            new("Preparing terrain graphics...", () => Geometry.InitializeTerrainGraphics(Targets)),
            new("Preparing path graphics...", () => Geometry.InitializePathGraphics(Targets)),
            new("Preparing railing graphics...", () => Geometry.InitializePathRailingGraphics(Targets)),
            new("Preparing path support graphics...", () => Geometry.InitializePathSupportGraphics(Targets)),
            new("Preparing water graphics...", () => Geometry.InitializeWaterGraphics(Targets)),
            new("Creating model texture resources...", () => models = new ParkModelResources(shared, Targets)),
            new("Preparing shadow graphics...", () => Targets.InitializeShadowResources(Models, Geometry)),
            new("Initializing sky textures...", () => Targets.InitializeSkyTextures()),
            new("Uploading terrain textures...", () => Geometry.TerrainGraphicsResources!.CreateTextureResources(shared.CommandPool)),
            new("Uploading path textures...", () => Geometry.PathGraphicsResources!.CreateTextureResources(shared.CommandPool)),
            new("Finalizing park renderer...", () => Models.SetParkTextureStartIndex())
        ]);
    }

    public bool AdvanceInitialization()
    {
        if (resizePending && targets?.UniformBufferResources is not null) {
            targets.RecreateSwapchain(models);
            resizePending = false;
            return false;
        }
        return initialization.Advance();
    }

    public void DeferResize()
    {
        resizePending = true;
        models?.ModelTextureHeap?.SetCommandPool(shared.CommandPool);
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;

        var vk = shared.Vk;
        var device = shared.LogicalDevice;
        if (vk is not null && device.Handle != 0)
            vk.DeviceWaitIdle(device);

        Cleanup.Aggregate(o => o
            .Run(() => models?.DisposeParkModels())
            .Run(() => geometry?.DisposeBeforeShadowGraphics())
            .Run(() => targets?.DisposeShadowGraphics())
            .Run(() => geometry?.DisposeAfterShadowGraphics())
            .Run(() => models?.DisposeTextureHeap())
            .Run(() => targets?.Dispose()));
    }
}