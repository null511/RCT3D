using RCT3D.Configuration;
using RCT3D.Render.Buffers;
using RCT3D.Render.Shaders;
using Silk.NET.Maths;
using Silk.NET.Vulkan;

namespace RCT3D.Render.Park;

internal sealed unsafe class ParkRenderTargetResources : IDisposable
{
    private readonly VulkanRenderResources shared;

    private bool isDisposed;
    private bool isShadowGraphicsDisposed;

    public VulkanDeviceContext DeviceContext => shared.DeviceContext!;
    public CommandPool CommandPool => shared.CommandPool;
    public Vk Vk => shared.Vk!;
    public Device LogicalDevice => shared.LogicalDevice;
    public Queue GraphicsQueue => shared.GraphicsQueue;
    public Extent2D SwapchainExtent => shared.SwapchainExtent;
    public RenderPass RenderPass => shared.RenderPass;
    public DeferredRenderTargets? DeferredTargets { get; private set; }
    public SkyRenderTargets? SkyTargets { get; private set; }
    public DeferredPassResources? DeferredPassResources { get; private set; }
    public UniformBufferResources? UniformBufferResources { get; private set; }
    public ShadowGraphicsResources? ShadowGraphicsResources { get; private set; }

    public ParkRenderTargetResources(VulkanRenderResources shared, GraphicsOptionsSettings graphicsOptions)
    {
        this.shared = shared;
        shared.EnsureInitialized();

        try {
            DeferredTargets = new DeferredRenderTargets(DeviceContext, SwapchainExtent,
                graphicsOptions.ShadowResolution, graphicsOptions.ShadowRadius);

            SkyTargets = new SkyRenderTargets(DeviceContext);
        }
        catch (Exception initializationFailure) {
            try {
                Dispose();
            }
            catch (Exception cleanupFailure) {
                throw new AggregateException("Park render target initialization and cleanup failed.", initializationFailure, cleanupFailure);
            }

            throw;
        }
    }

    public void InitializeFrameResources()
    {
        UniformBufferResources = new UniformBufferResources(DeviceContext, VulkanRenderResources.MaxFramesInFlight);
        DeferredPassResources = new DeferredPassResources(DeviceContext, RenderPass, DeferredTargets!, SkyTargets!, UniformBufferResources);
    }

    public void InitializeShadowResources(ParkModelResources models, ParkGeometryResources geometry)
    {
        ShadowGraphicsResources = new ShadowGraphicsResources(DeviceContext, DeferredTargets!.ShadowTargets!.RenderPass,
            UniformBufferResources!.DescriptorSetLayout, models.ModelTextureHeap!.DescriptorSetLayout,
            models.ModelTextureHeap.SamplerDescriptorSetLayout, geometry.PathGraphicsResources!.TextureDescriptorSetLayout);
    }

    public void InitializeSkyTextures()
    {
        var commandBuffer = default(CommandBuffer);

        var allocateInfo = new CommandBufferAllocateInfo {
            SType = StructureType.CommandBufferAllocateInfo,
            CommandPool = CommandPool,
            Level = CommandBufferLevel.Primary,
            CommandBufferCount = 1
        };

        if (Vk.AllocateCommandBuffers(LogicalDevice, in allocateInfo, &commandBuffer) != Result.Success)
            throw new InvalidOperationException("Failed to allocate the sky initialization command buffer.");

        try {
            var beginInfo = new CommandBufferBeginInfo {
                SType = StructureType.CommandBufferBeginInfo,
                Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
            };

            if (Vk.BeginCommandBuffer(commandBuffer, in beginInfo) != Result.Success)
                throw new InvalidOperationException("Failed to begin the sky initialization command buffer.");

            var skyTargets = SkyTargets!;
            var skyPasses = DeferredPassResources!;
            var uniformDescriptorSet = UniformBufferResources!.GetDescriptorSet(0);
            RecordSkyImageBarrier(commandBuffer, skyTargets.SkyTransmitImage,
                ImageLayout.Undefined, ImageLayout.General,
                PipelineStageFlags.TopOfPipeBit, AccessFlags.None,
                PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderWriteBit);

            skyPasses.SkyTransmit.Dispatch(commandBuffer, 0, uniformDescriptorSet, new Vector2D<uint>(256, 64));
            RecordSkyImageBarrier(commandBuffer, skyTargets.SkyTransmitImage,
                ImageLayout.General, ImageLayout.ShaderReadOnlyOptimal,
                PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderWriteBit,
                PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.FragmentShaderBit, AccessFlags.ShaderReadBit);

            RecordSkyImageBarrier(commandBuffer, skyTargets.SkyMultiscatterImage,
                ImageLayout.Undefined, ImageLayout.General,
                PipelineStageFlags.TopOfPipeBit, AccessFlags.None,
                PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderWriteBit);

            skyPasses.SkyMultiscatter.Dispatch(commandBuffer, 0, uniformDescriptorSet, new Vector2D<uint>(32, 32));
            RecordSkyImageBarrier(commandBuffer, skyTargets.SkyMultiscatterImage,
                ImageLayout.General, ImageLayout.ShaderReadOnlyOptimal,
                PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderWriteBit,
                PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderReadBit);

            RecordSkyImageBarrier(commandBuffer, skyTargets.SkyIrradianceImage,
                ImageLayout.Undefined, ImageLayout.TransferDstOptimal,
                PipelineStageFlags.TopOfPipeBit, AccessFlags.None,
                PipelineStageFlags.TransferBit, AccessFlags.TransferWriteBit);

            var irradianceClearColor = new ClearColorValue(0.0f, 0.0f, 0.0f, 0.0f);
            var irradianceSubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
            Vk.CmdClearColorImage(commandBuffer, skyTargets.SkyIrradianceImage, ImageLayout.TransferDstOptimal,
                &irradianceClearColor, 1, &irradianceSubresourceRange);

            RecordSkyImageBarrier(commandBuffer, skyTargets.SkyIrradianceImage,
                ImageLayout.TransferDstOptimal, ImageLayout.General,
                PipelineStageFlags.TransferBit, AccessFlags.TransferWriteBit,
                PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit);

            if (Vk.EndCommandBuffer(commandBuffer) != Result.Success)
                throw new InvalidOperationException("Failed to end the sky initialization command buffer.");

            var submitInfo = new SubmitInfo {
                SType = StructureType.SubmitInfo,
                CommandBufferCount = 1,
                PCommandBuffers = &commandBuffer,
            };

            if (Vk.QueueSubmit(GraphicsQueue, 1, in submitInfo, default) != Result.Success)
                throw new InvalidOperationException("Failed to submit the sky initialization commands.");

            if (Vk.QueueWaitIdle(GraphicsQueue) != Result.Success)
                throw new InvalidOperationException("Failed to wait for sky initialization commands.");
        }
        finally {
            Vk.FreeCommandBuffers(LogicalDevice, CommandPool, 1, &commandBuffer);
        }
    }

    private void RecordSkyImageBarrier(CommandBuffer commandBuffer, Image image, ImageLayout oldLayout, ImageLayout newLayout,
        PipelineStageFlags sourceStage, AccessFlags sourceAccess, PipelineStageFlags destinationStage, AccessFlags destinationAccess)
    {
        var barrier = new ImageMemoryBarrier {
            SType = StructureType.ImageMemoryBarrier,
            OldLayout = oldLayout,
            NewLayout = newLayout,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
            DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            Image = image,
            SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1),
            SrcAccessMask = sourceAccess,
            DstAccessMask = destinationAccess
        };

        Vk.CmdPipelineBarrier(commandBuffer, sourceStage, destinationStage, 0, 0, null, 0, null, 1, &barrier);
    }

    public void ApplyShadowSettings(uint resolution, float radius, ParkModelResources models, ParkGeometryResources geometry)
    {
        var deferredTargets = DeferredTargets ?? throw new InvalidOperationException("Deferred render targets are unavailable.");
        var currentTargets = deferredTargets.ShadowTargets ?? throw new InvalidOperationException("Shadow render targets are unavailable.");
        
        if (currentTargets.Resolution == resolution) {
            currentTargets.UpdateRadius(radius);
            return;
        }

        if (Vk.DeviceWaitIdle(LogicalDevice) != Result.Success)
            throw new InvalidOperationException("Failed to wait for the Vulkan device before applying shadow resolution.");

        var replacementTargets = new ShadowRenderTargets(DeviceContext, currentTargets.DepthFormat, resolution, radius);
        ShadowGraphicsResources? replacementGraphics = null;
        DeferredPassResources? replacementPasses = null;
        (IDisposable? Water, IDisposable? PathSurface) previousGeometry = default;

        try {
            replacementGraphics = new ShadowGraphicsResources(DeviceContext, replacementTargets.RenderPass,
                UniformBufferResources!.DescriptorSetLayout, models.ModelTextureHeap!.DescriptorSetLayout,
                models.ModelTextureHeap.SamplerDescriptorSetLayout, geometry.PathGraphicsResources!.TextureDescriptorSetLayout);
            deferredTargets.SetShadowTargets(replacementTargets);
            replacementPasses = new DeferredPassResources(DeviceContext, RenderPass, deferredTargets, SkyTargets!, UniformBufferResources!);
            previousGeometry = geometry.ReplaceShadowDependentResources(this);
        }
        catch (Exception replacementFailure) {
            deferredTargets.SetShadowTargets(currentTargets);

            try {
                Cleanup.Aggregate(o => o
                    .Run(() => replacementPasses?.Dispose())
                    .Run(() => replacementGraphics?.Dispose())
                    .Run(replacementTargets.Dispose));
            }
            catch (Exception cleanupFailure) {
                throw new AggregateException("Shadow replacement and cleanup failed.", replacementFailure, cleanupFailure);
            }

            throw;
        }

        var previousGraphics = ShadowGraphicsResources;
        var previousPasses = DeferredPassResources;
        ShadowGraphicsResources = replacementGraphics;
        DeferredPassResources = replacementPasses;

        Cleanup.Aggregate(o => o
            .Run(() => geometry.DisposeReplacedShadowDependentResources(previousGeometry))
            .Run(() => previousPasses?.Dispose())
            .Run(() => previousGraphics?.Dispose())
            .Run(currentTargets.Dispose));
    }

    public void RecreateSwapchain(ParkModelResources? models)
    {
        if (Vk.DeviceWaitIdle(LogicalDevice) != Result.Success)
            throw new InvalidOperationException("Failed to wait for the Vulkan device before resizing park resources.");

        models?.ModelTextureHeap?.SetCommandPool(CommandPool);
        var previousPasses = DeferredPassResources;
        DeferredPassResources = null;
        previousPasses?.Dispose();
        DeferredTargets!.Resize(SwapchainExtent);
        DeferredPassResources = new DeferredPassResources(DeviceContext, RenderPass, DeferredTargets, SkyTargets!, UniformBufferResources!);
    }

    public void DisposeShadowGraphics()
    {
        if (isShadowGraphicsDisposed) return;

        isShadowGraphicsDisposed = true;
        var graphics = ShadowGraphicsResources;
        ShadowGraphicsResources = null;
        graphics?.Dispose();
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;

        try {
            Cleanup.Aggregate(o => o
                .Run(DisposeShadowGraphics)
                .Run(() => DeferredPassResources?.Dispose())
                .Run(() => DeferredTargets?.Dispose())
                .Run(() => SkyTargets?.Dispose())
                .Run(() => UniformBufferResources?.Dispose()));
        }
        finally {
            DeferredPassResources = null;
            DeferredTargets = null;
            SkyTargets = null;
            UniformBufferResources = null;
        }
    }
}
