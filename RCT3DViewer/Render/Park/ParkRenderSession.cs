namespace RCT3D.Render.Park;

internal sealed class ParkRenderSession : IDisposable
{
    private readonly VulkanRenderResources shared;

    private bool isDisposed;

    public ParkRenderTargetResources Targets { get; private set; }
    public ParkGeometryResources Geometry { get; private set; }
    public ParkModelResources Models { get; private set; }


    public ParkRenderSession(VulkanRenderResources shared, ParkStartupData startup)
    {
        this.shared = shared;

        try {
            Targets = new ParkRenderTargetResources(shared, startup.GraphicsOptions);
            Geometry = new ParkGeometryResources(shared, startup.TerrainMaterials, startup.PathMaterials,
                startup.PathAccessoryAssets, startup.TreeSceneryAssets, startup.WallSceneryAssets);
            Targets.InitializeFrameResources();
            Geometry.InitializeGraphics(Targets);
            Models = new ParkModelResources(shared, Targets);
            Targets.InitializeShadowResources(Models, Geometry);
            Targets.InitializeSkyTextures();
            Geometry.InitializeTextures();
            Models.SetParkTextureStartIndex();
        }
        catch (Exception initializationFailure) {
            try {
                Dispose();
            }
            catch (Exception cleanupFailure) {
                throw new AggregateException("Park render session initialization and cleanup failed.", initializationFailure, cleanupFailure);
            }

            throw;
        }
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
            .Run(() => Models.DisposeParkModels())
            .Run(() => Geometry.DisposeBeforeShadowGraphics())
            .Run(() => Targets.DisposeShadowGraphics())
            .Run(() => Geometry.DisposeAfterShadowGraphics())
            .Run(() => Models.DisposeTextureHeap())
            .Run(() => Targets.Dispose()));
    }
}