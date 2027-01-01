using RCT3D.Render;
using RCT3D.Render.Shaders;
using Silk.NET.Maths;
using Silk.NET.Vulkan;

namespace RCT3D.Workshop;

internal sealed unsafe class PreviewPostProcess(VulkanRenderResources resources) : IDisposable
{
    private DeferredRenderTargets? sharedPasses;
    private ComputePipelineLibrary? pipelines;
    private FullscreenPassResources? finalPipeline;
    private DeferredRenderTargets? targets;
    private SsaoPassResources? ssao;
    private ComputePassResources? lighting;
    private ComputePassResources? resolve;
    private ComputePassResources? tonemap;
    private FullscreenPassResources? final;
    private readonly bool[] primaryInitialized = new bool[2];
    private readonly bool[] historyInitialized = new bool[2];
    private int historyRead = 1;
    private int presented;
    private bool historyValid;

    public RenderPass RenderPass => sharedPasses!.GBufferRenderPass;
    public Extent2D Extent => targets!.Extent;
    public bool SsaoSupported => resources.DeviceContext!.SupportsSsao;
    public bool HistoryValid => historyValid;

    public void Initialize()
    {
        var context = resources.DeviceContext!;
        try {
            sharedPasses = new DeferredRenderTargets(context);
            context.DeferredPasses = sharedPasses;
            pipelines = new ComputePipelineLibrary(context, resources.UniformBuffers.DescriptorSetLayout, true);
            context.ComputePipelines = pipelines;
            finalPipeline = new FullscreenPassResources(context, resources.RenderPass, "post/workshop_final", resources.UniformBuffers.DescriptorSetLayout, 1);
            context.FinalPipeline = finalPipeline;
        }
        catch {
            Dispose();
            throw;
        }
    }

    public void EnsureSize(Extent2D extent)
    {
        if (targets is not null && targets.Extent.Width == extent.Width && targets.Extent.Height == extent.Height) return;
        WaitIdle();
        DestroyTargets();
        var context = resources.DeviceContext!;
        var layout = resources.UniformBuffers.DescriptorSetLayout;
        try {
            targets = new DeferredRenderTargets(context, extent);
            if (targets.Ssao is not null) ssao = new SsaoPassResources(context, targets, layout);
            var ao = targets.Ssao?.VisibilityView ?? targets.AlbedoView;
            ImageView[] LightingInputs(ImageView visibility) =>
                [targets.AlbedoView, targets.NormalsView, targets.SpecularView, targets.DepthView, visibility];
            ImageLayout[] lightingLayouts = [ImageLayout.ShaderReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal,
                ImageLayout.ShaderReadOnlyOptimal, ImageLayout.DepthStencilReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal];
            lighting = new ComputePassResources(context, "post/workshop_lighting", layout,
                [LightingInputs(targets.AlbedoView), LightingInputs(ao)],
                [targets.Primary(0).View, targets.Primary(0).View], [lightingLayouts, lightingLayouts]);

            var resolveInputs = new ImageView[4][];
            var resolveOutputs = new ImageView[4][];
            var resolveLayouts = new ImageLayout[4][];
            for (var write = 0; write < 2; write++) {
                for (var valid = 0; valid < 2; valid++) {
                    var index = write * 2 + valid;
                    resolveInputs[index] = [targets.Primary(0).View, valid != 0 ? targets.TaaHistory(write ^ 1).View : targets.Primary(0).View,
                        targets.DepthView, targets.VehicleMotionView];
                    resolveOutputs[index] = [targets.Primary(1).View, targets.TaaHistory(write).View];
                    resolveLayouts[index] = [ImageLayout.ShaderReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal,
                        ImageLayout.DepthStencilReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal];
                }
            }
            resolve = new ComputePassResources(context, "post/taa_resolve", layout, resolveInputs, resolveOutputs, resolveLayouts);
            tonemap = new ComputePassResources(context, "post/tonemap", layout,
                [[targets.Primary(0).View], [targets.Primary(1).View]], [targets.Primary(1).View, targets.Primary(0).View]);
            final = new FullscreenPassResources(context, resources.RenderPass, "post/workshop_final", layout,
                [[targets.Primary(0).View], [targets.Primary(1).View]]);
        }
        catch {
            DestroyTargets();
            throw;
        }
    }

    public void InvalidateHistory() => historyValid = false;

    public void BeginGeometry(CommandBuffer commandBuffer)
    {
        var clear = stackalloc ClearValue[5];
        for (var i = 0; i < 4; i++) clear[i] = new ClearValue { Color = new ClearColorValue(0, 0, 0, 0) };
        clear[4] = new ClearValue { DepthStencil = new ClearDepthStencilValue { Depth = 1 } };
        var begin = new RenderPassBeginInfo {
            SType = StructureType.RenderPassBeginInfo,
            RenderPass = targets!.GBufferRenderPass,
            Framebuffer = targets.GBufferFramebuffer,
            RenderArea = new Rect2D(new Offset2D(0, 0), targets.Extent),
            ClearValueCount = 5,
            PClearValues = clear,
        };
        resources.Vk!.CmdBeginRenderPass(commandBuffer, in begin, SubpassContents.Inline);
    }

    public void Record(CommandBuffer commandBuffer, uint frame, bool enableSsao, bool enableTaa, bool showSsao)
    {
        var vk = resources.Vk!;
        vk.CmdEndRenderPass(commandBuffer);
        var uniforms = resources.UniformBuffers.GetDescriptorSet(frame);
        var size = new Vector2D<uint>(Extent.Width, Extent.Height);
        if (enableSsao) ssao!.Record(commandBuffer, uniforms);
        Write(commandBuffer, targets!.Primary(0).Image, primaryInitialized[0], true);
        lighting!.Dispatch(commandBuffer, enableSsao ? 1 : 0, uniforms, size);
        Write(commandBuffer, targets.Primary(0).Image, true, false);
        primaryInitialized[0] = true;
        presented = 0;

        if (enableTaa && !showSsao) {
            var historyWrite = historyRead ^ 1;
            Write(commandBuffer, targets.Primary(1).Image, primaryInitialized[1], true);
            Write(commandBuffer, targets.TaaHistory(historyWrite).Image, historyInitialized[historyWrite], true);
            resolve!.Dispatch(commandBuffer, historyWrite * 2 + (historyValid ? 1 : 0), uniforms, size);
            Write(commandBuffer, targets.Primary(1).Image, true, false);
            Write(commandBuffer, targets.TaaHistory(historyWrite).Image, true, false);
            primaryInitialized[1] = true;
            historyInitialized[historyWrite] = true;
            historyRead = historyWrite;
            historyValid = true;
            presented = 1;
        }
        else historyValid = false;

        if (!showSsao) {
            var output = presented ^ 1;
            Write(commandBuffer, targets.Primary(output).Image, primaryInitialized[output], true);
            tonemap!.Dispatch(commandBuffer, presented, uniforms, size);
            Write(commandBuffer, targets.Primary(output).Image, true, false);
            primaryInitialized[output] = true;
            presented = output;
        }
    }

    public void Draw(CommandBuffer commandBuffer, uint frame) =>
        final!.Draw(commandBuffer, presented, resources.UniformBuffers.GetDescriptorSet(frame));

    private void Write(CommandBuffer commandBuffer, Image image, bool initialized, bool begin)
    {
        var readers = PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.FragmentShaderBit;
        var barrier = new ImageMemoryBarrier {
            SType = StructureType.ImageMemoryBarrier,
            OldLayout = begin ? (initialized ? ImageLayout.ShaderReadOnlyOptimal : ImageLayout.Undefined) : ImageLayout.General,
            NewLayout = begin ? ImageLayout.General : ImageLayout.ShaderReadOnlyOptimal,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
            DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            Image = image,
            SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1),
            SrcAccessMask = begin ? (initialized ? AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit : AccessFlags.None) : AccessFlags.ShaderWriteBit,
            DstAccessMask = begin ? AccessFlags.ShaderWriteBit : AccessFlags.ShaderReadBit,
        };
        resources.Vk!.CmdPipelineBarrier(commandBuffer,
            begin ? (initialized ? readers : PipelineStageFlags.TopOfPipeBit) : PipelineStageFlags.ComputeShaderBit,
            begin ? PipelineStageFlags.ComputeShaderBit : readers, 0, 0, null, 0, null, 1, &barrier);
    }

    private void WaitIdle()
    {
        var result = resources.Vk!.DeviceWaitIdle(resources.LogicalDevice);
        if (result != Result.Success) throw new InvalidOperationException($"Failed to synchronize Workshop preview targets: {result}.");
    }

    private void DestroyTargets()
    {
        final?.Dispose(); final = null;
        tonemap?.Dispose(); tonemap = null;
        resolve?.Dispose(); resolve = null;
        lighting?.Dispose(); lighting = null;
        ssao?.Dispose(); ssao = null;
        targets?.Dispose(); targets = null;
        Array.Clear(primaryInitialized);
        Array.Clear(historyInitialized);
        historyRead = 1;
        historyValid = false;
    }

    public void Dispose()
    {
        if (sharedPasses is null) return;
        WaitIdle();
        DestroyTargets();
        finalPipeline?.Dispose(); finalPipeline = null;
        pipelines?.Dispose(); pipelines = null;
        sharedPasses.Dispose(); sharedPasses = null;
    }
}
