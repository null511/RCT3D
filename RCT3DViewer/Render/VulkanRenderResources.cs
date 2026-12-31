using RCT3D.Render.Buffers;
using RCT3D.Render.Paths;
using RCT3D.Render.Peep;
using RCT3D.Render.Shaders;
using RCT3D.Render.Terrain;
using Silk.NET.Vulkan;
using Silk.NET.Windowing;
using Semaphore = Silk.NET.Vulkan.Semaphore;

namespace RCT3D.Render;

internal sealed unsafe class VulkanRenderResources(IWindow window) : IDisposable
{
    public const int MaxFramesInFlight = 2;

    private bool isDisposed;
    private UniformBufferResources? sharedUniformBuffers;
    private ComputePipelineLibrary? computePipelines;
    private FullscreenPassResources? finalPipeline;
    private DeferredRenderTargets? deferredPasses;
    private ShadowRenderTargets? shadowPass;
    private ShadowGraphicsResources? shadowPipelines;
    private ModelTextureHeap? modelTextureHeap;

    public bool IsInitialized { get; private set; }
    public bool EnableScenePipelines { get; init; } = true;
    public VulkanDeviceContext? DeviceContext { get; private set; }
    public SwapchainResources? SwapchainResources { get; private set; }
    public CommandPool CommandPool { get; private set; }
    public CommandBuffer[] CommandBuffers { get; private set; } = Array.Empty<CommandBuffer>();
    public Semaphore[] ImageAvailableSemaphores { get; private set; } = Array.Empty<Semaphore>();
    public Semaphore[] RenderFinishedSemaphores { get; private set; } = Array.Empty<Semaphore>();
    public Fence[] InFlightFences { get; private set; } = Array.Empty<Fence>();
    public Fence[] ImagesInFlight { get; private set; } = Array.Empty<Fence>();
    public ImGuiVulkanRenderer? ImGuiRenderer { get; private set; }
    public GpuTimestampQueries? GpuTimestamps { get; private set; }
    public UniformBufferResources UniformBuffers => sharedUniformBuffers ?? throw new InvalidOperationException("Shared uniform buffers are not initialized.");
    public ModelTextureHeap ModelTextureHeap => modelTextureHeap ?? throw new InvalidOperationException("Shared model texture heap is not initialized.");

    public Vk? Vk => DeviceContext?.Api;
    public Device LogicalDevice => DeviceContext?.LogicalDevice ?? default;
    public Queue GraphicsQueue => DeviceContext?.GraphicsQueue ?? default;
    public uint GraphicsQueueFamilyIndex => DeviceContext?.GraphicsQueueFamilyIndex ?? 0;
    public SwapchainKHR Swapchain => SwapchainResources?.Swapchain ?? default;
    public Image[] SwapchainImages => SwapchainResources?.Images ?? Array.Empty<Image>();
    public Framebuffer[] Framebuffers => SwapchainResources?.Framebuffers ?? Array.Empty<Framebuffer>();
    public Extent2D SwapchainExtent => SwapchainResources?.Extent ?? default;
    public RenderPass RenderPass => SwapchainResources?.RenderPass ?? default;

    public void Initialize()
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);

        if (IsInitialized)
            throw new InvalidOperationException("Shared Vulkan resources are already initialized.");

        try {
            InitializeCore();
            IsInitialized = true;
        }
        catch {
            Dispose();
            throw;
        }
    }

    private void InitializeCore()
    {
        DeviceContext = VulkanDeviceContext.Create(window);
        SwapchainResources = new SwapchainResources(DeviceContext, window);
        SwapchainResources.CreateSwapchain();
        SwapchainResources.CreateImageViews();
        SwapchainResources.CreateDepthResources();
        SwapchainResources.CreateRenderPass();
        SwapchainResources.CreateFramebuffers();

        CreateCommandInfrastructure();
        CreateSyncPrimitives();

        sharedUniformBuffers = new UniformBufferResources(DeviceContext, MaxFramesInFlight);
        if (EnableScenePipelines) {
            deferredPasses = new DeferredRenderTargets(DeviceContext);
            DeviceContext.DeferredPasses = deferredPasses;
            modelTextureHeap = new ModelTextureHeap(DeviceContext, CommandPool);
            InitializeModelPipelines(deferredPasses.GBufferRenderPass, sharedUniformBuffers.DescriptorSetLayout, modelTextureHeap);
            var waterPipeline = new WaterGraphicsResources(DeviceContext, deferredPasses.WaterRenderPass,
                sharedUniformBuffers.DescriptorSetLayout, null, null);
            try {
                waterPipeline.InitializeNormalTexture(CommandPool);
                waterPipeline.CreatePipeline();
                DeviceContext.WaterPipeline = waterPipeline;
            }
            catch {
                waterPipeline.Dispose();
                throw;
            }
            DeviceContext.TerrainPipelines = new TerrainPipelineLibrary(DeviceContext, deferredPasses.GBufferRenderPass,
                sharedUniformBuffers.DescriptorSetLayout, modelTextureHeap);
            shadowPass = new ShadowRenderTargets(DeviceContext, deferredPasses.DepthFormat);
            DeviceContext.ShadowPass = shadowPass;
            shadowPipelines = new ShadowGraphicsResources(DeviceContext, shadowPass.RenderPass, sharedUniformBuffers.DescriptorSetLayout,
                modelTextureHeap.DescriptorSetLayout, modelTextureHeap.SamplerDescriptorSetLayout,
                DeviceContext.TerrainPipelines.Get("pathStructure").TextureDescriptorSetLayout);
            DeviceContext.ShadowPipelines = shadowPipelines;
            if (DeviceContext.SupportsPathTextureNonUniformIndexing)
                DeviceContext.PathSurfacePipeline = new PathSurfaceGraphicsResources(DeviceContext, deferredPasses.GBufferRenderPass,
                    shadowPass.RenderPass, sharedUniformBuffers.DescriptorSetLayout);
            DeviceContext.PeepPipeline = new PeepBillboardRenderer(DeviceContext, deferredPasses.GBufferRenderPass, shadowPass.RenderPass,
                sharedUniformBuffers.DescriptorSetLayout, CommandPool, MaxFramesInFlight, true);
            computePipelines = new ComputePipelineLibrary(DeviceContext, sharedUniformBuffers.DescriptorSetLayout);
            DeviceContext.ComputePipelines = computePipelines;
            finalPipeline = new FullscreenPassResources(DeviceContext, RenderPass, "post/final", sharedUniformBuffers.DescriptorSetLayout, 1);
            DeviceContext.FinalPipeline = finalPipeline;
        }

        ImGuiRenderer = new ImGuiVulkanRenderer(Vk!, DeviceContext.PhysicalDevice, LogicalDevice, GraphicsQueue, RenderPass, CommandPool,
            DeviceContext.Shaders, SwapchainImages.Length);
    }

    public void InitializeModelPipelines(RenderPass renderPass, DescriptorSetLayout uniformLayout, ModelTextureHeap textureHeap)
    {
        var context = DeviceContext ?? throw new InvalidOperationException("Vulkan device is not initialized.");
        if (context.VehiclePipeline is not null || context.ModelPipeline is not null)
            throw new InvalidOperationException("Model pipelines are already initialized.");

        context.VehiclePipeline = CreatePipeline(true);
        context.ModelPipeline = CreatePipeline(false);

        TerrainGraphicsResources CreatePipeline(bool vehicle)
        {
            var resources = new TerrainGraphicsResources(context, renderPass, uniformLayout,
                new MaterialTextureArrayData(1, 1, 1, [255, 255, 255, 255], null, null),
                useInstances: true, shaderNameOverride: Path.Combine("object", vehicle ? "vehicle" : "model"),
                createWireframePipeline: !vehicle, sharedModelMaterialDescriptorSetLayout: textureHeap.DescriptorSetLayout,
                sharedModelSamplerDescriptorSetLayout: textureHeap.SamplerDescriptorSetLayout, useVehicleMotion: vehicle);
            try {
                resources.CreatePipeline();
                return resources;
            }
            catch {
                resources.Dispose();
                throw;
            }
        }
    }

    public void RecreateSwapchain()
    {
        EnsureInitialized();

        if (Vk!.DeviceWaitIdle(LogicalDevice) != Result.Success)
            throw new Exception("Failed to wait for the Vulkan device before recreating the swapchain.");

        GpuTimestamps?.InvalidateAfterDeviceIdle();
        DestroySyncPrimitives();

        if (CommandPool.Handle != 0)
            Vk.DestroyCommandPool(LogicalDevice, CommandPool, null);

        CommandPool = default;
        CommandBuffers = Array.Empty<CommandBuffer>();
        SwapchainResources!.Recreate();
        CreateCommandInfrastructure();
        CreateSyncPrimitives();
        modelTextureHeap?.SetCommandPool(CommandPool);
        ImGuiRenderer?.ResizeBuffers(SwapchainImages.Length);
    }

    private void CreateCommandInfrastructure()
    {
        CommandPoolCreateInfo poolInfo = new() {
            SType = StructureType.CommandPoolCreateInfo,
            QueueFamilyIndex = GraphicsQueueFamilyIndex,
            Flags = CommandPoolCreateFlags.ResetCommandBufferBit
        };

        if (Vk!.CreateCommandPool(LogicalDevice, in poolInfo, null, out var commandPool) != Result.Success)
            throw new InvalidOperationException("Failed to create the Vulkan command pool.");

        CommandPool = commandPool;

        CommandBufferAllocateInfo allocInfo = new() {
            SType = StructureType.CommandBufferAllocateInfo,
            CommandPool = CommandPool,
            Level = CommandBufferLevel.Primary,
            CommandBufferCount = (uint)Framebuffers.Length,
        };

        CommandBuffers = new CommandBuffer[Framebuffers.Length];
        fixed (CommandBuffer* cbPtr = CommandBuffers)
            if (Vk.AllocateCommandBuffers(LogicalDevice, in allocInfo, cbPtr) != Result.Success)
                throw new InvalidOperationException("Failed to allocate the frame command buffers.");
    }

    private void CreateSyncPrimitives()
    {
        SemaphoreCreateInfo semaphoreInfo = new() { SType = StructureType.SemaphoreCreateInfo };
        FenceCreateInfo fenceInfo = new() { SType = StructureType.FenceCreateInfo, Flags = FenceCreateFlags.SignaledBit };

        var imageCount = SwapchainImages.Length;
        ImageAvailableSemaphores = new Semaphore[MaxFramesInFlight];
        RenderFinishedSemaphores = new Semaphore[imageCount];
        InFlightFences = new Fence[MaxFramesInFlight];

        for (var i = 0; i < MaxFramesInFlight; i++)
            Vk!.CreateSemaphore(LogicalDevice, in semaphoreInfo, null, out ImageAvailableSemaphores[i]);

        for (var i = 0; i < imageCount; i++)
            Vk!.CreateSemaphore(LogicalDevice, in semaphoreInfo, null, out RenderFinishedSemaphores[i]);

        for (uint i = 0; i < MaxFramesInFlight; i++)
            Vk!.CreateFence(LogicalDevice, in fenceInfo, null, out InFlightFences[i]);

        ImagesInFlight = new Fence[imageCount];
        for (var i = 0; i < ImagesInFlight.Length; i++)
            ImagesInFlight[i] = new Fence();
    }

    private void DestroySyncPrimitives()
    {
        if (Vk is null || LogicalDevice.Handle == 0) return;

        foreach (var semaphore in ImageAvailableSemaphores) {
            if (semaphore.Handle != 0)
                Vk.DestroySemaphore(LogicalDevice, semaphore, null);
        }

        foreach (var semaphore in RenderFinishedSemaphores) {
            if (semaphore.Handle != 0)
                Vk.DestroySemaphore(LogicalDevice, semaphore, null);
        }

        foreach (var fence in InFlightFences) {
            if (fence.Handle != 0)
                Vk.DestroyFence(LogicalDevice, fence, null);
        }

        ImageAvailableSemaphores = Array.Empty<Semaphore>();
        RenderFinishedSemaphores = Array.Empty<Semaphore>();
        InFlightFences = Array.Empty<Fence>();
        ImagesInFlight = Array.Empty<Fence>();
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;

        var vk = Vk;
        var logicalDevice = LogicalDevice;
        if (vk is not null && logicalDevice.Handle != 0) {
            vk.DeviceWaitIdle(logicalDevice);
            GpuTimestamps?.Dispose();
            GpuTimestamps = null;
            ImGuiRenderer?.Dispose();
            ImGuiRenderer = null;
            DeviceContext?.PeepPipeline?.Dispose();
            DeviceContext?.PathSurfacePipeline?.Dispose();
            shadowPipelines?.Dispose();
            shadowPipelines = null;
            shadowPass?.Dispose();
            shadowPass = null;
            DeviceContext?.TerrainPipelines?.Dispose();
            DeviceContext?.WaterPipeline?.Dispose();
            DeviceContext?.VehiclePipeline?.Dispose();
            DeviceContext?.ModelPipeline?.Dispose();
            if (DeviceContext is not null) {
                DeviceContext.TerrainPipelines = null;
                DeviceContext.VehiclePipeline = null;
                DeviceContext.ModelPipeline = null;
            }
            finalPipeline?.Dispose();
            finalPipeline = null;
            computePipelines?.Dispose();
            computePipelines = null;
            modelTextureHeap?.Dispose();
            modelTextureHeap = null;
            deferredPasses?.Dispose();
            deferredPasses = null;
            sharedUniformBuffers?.Dispose();
            sharedUniformBuffers = null;
            DestroySyncPrimitives();

            if (CommandPool.Handle != 0)
                vk.DestroyCommandPool(logicalDevice, CommandPool, null);

            CommandPool = default;
            CommandBuffers = Array.Empty<CommandBuffer>();
        }

        SwapchainResources?.Dispose();
        SwapchainResources = null;
        DeviceContext?.Dispose();
        DeviceContext = null;
        IsInitialized = false;
    }

    public void EnsureInitialized()
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);

        if (!IsInitialized)
            throw new InvalidOperationException("Shared Vulkan resources have not been initialized by the window load event.");
    }

    public GpuTimestampQueries EnsureGpuTimestamps()
    {
        EnsureInitialized();
        return GpuTimestamps ??= new GpuTimestampQueries(DeviceContext!, MaxFramesInFlight);
    }

    public void BeginCommands(CommandBuffer commandBuffer)
    {
        EnsureInitialized();

        if (Vk!.ResetCommandBuffer(commandBuffer, 0) != Result.Success)
            throw new InvalidOperationException($"Failed to reset command buffer {commandBuffer}.");

        var beginInfo = new CommandBufferBeginInfo {
            SType = StructureType.CommandBufferBeginInfo,
        };

        if (Vk.BeginCommandBuffer(commandBuffer, in beginInfo) != Result.Success)
            throw new InvalidOperationException("Failed to begin command buffer.");
    }

    public void EndCommands(CommandBuffer commandBuffer, uint imageIndex, Action<CommandBuffer>? drawSceneOutput = null,
        uint? timestampFrame = null)
    {
        EnsureInitialized();

        var clearValues = stackalloc ClearValue[2];
        clearValues[0] = new ClearValue { Color = new ClearColorValue(0, 0, 0, 1) };
        clearValues[1] = new ClearValue { DepthStencil = new ClearDepthStencilValue { Depth = 1.0f, Stencil = 0 } };

        var renderPassBeginInfo = new RenderPassBeginInfo {
            SType = StructureType.RenderPassBeginInfo,
            RenderPass = RenderPass,
            Framebuffer = Framebuffers[imageIndex],
            RenderArea = new Rect2D {
                Offset = new Offset2D(0, 0),
                Extent = SwapchainExtent,
            },
            ClearValueCount = 2,
            PClearValues = clearValues,
        };

        Vk!.CmdBeginRenderPass(commandBuffer, in renderPassBeginInfo, SubpassContents.Inline);

        var viewport = new Viewport {
            X = 0,
            Y = 0,
            Width = (float)SwapchainExtent.Width,
            Height = (float)SwapchainExtent.Height,
            MinDepth = 0,
            MaxDepth = 1,
        };

        Vk.CmdSetViewport(commandBuffer, 0, 1, &viewport);

        var scissor = new Rect2D {
            Offset = new Offset2D(0, 0),
            Extent = SwapchainExtent,
        };

        Vk.CmdSetScissor(commandBuffer, 0, 1, &scissor);

        drawSceneOutput?.Invoke(commandBuffer);

        ImGuiRenderer?.Render(commandBuffer, imageIndex);

        Vk.CmdEndRenderPass(commandBuffer);
        if (timestampFrame is uint frameSlot)
            GpuTimestamps!.EndFrame(commandBuffer, frameSlot);

        if (Vk.EndCommandBuffer(commandBuffer) != Result.Success)
            throw new InvalidOperationException("Failed to end command buffer.");
    }
}
