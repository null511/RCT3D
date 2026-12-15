using Silk.NET.Vulkan;

namespace RCT3D.Render.Shaders;

internal sealed unsafe class SsaoPassResources : IDisposable
{
    private readonly VulkanDeviceContext context;
    private readonly SsaoRenderTargets targets;
    private readonly ComputePassResources? depth;
    private readonly ComputePassResources? reduce;
    private readonly ComputePassResources? evaluate;
    private readonly ComputePassResources? denoise;

    public SsaoPassResources(VulkanDeviceContext context, DeferredRenderTargets deferred, DescriptorSetLayout uniforms)
    {
        this.context = context;
        targets = deferred.Ssao ?? throw new ArgumentException("SSAO render targets are required.", nameof(deferred));
        try {
            depth = new ComputePassResources(context, "post/ssao_depth", uniforms,
                [[deferred.DepthView, deferred.NormalsView]], [targets.DepthLevels[0]],
                [[ImageLayout.DepthStencilReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal]]);

            if (targets.DepthLevels.Length > 1) {
                var inputs = targets.DepthLevels[..^1].Select(view => new[] { view }).ToArray();
                reduce = new ComputePassResources(context, "post/ssao_reduce", uniforms, inputs, targets.DepthLevels[1..]);
            }

            evaluate = new ComputePassResources(context, "post/ssao_evaluate", uniforms,
                [[targets.DepthView, deferred.NormalsView]], [targets.WorkingView]);
            denoise = new ComputePassResources(context, "post/ssao_denoise", uniforms,
                [[targets.WorkingView]], [targets.VisibilityView]);
        }
        catch {
            Dispose();
            throw;
        }
    }

    public void Record(CommandBuffer commandBuffer, DescriptorSet uniforms)
    {
        var extent = targets.LevelExtent(0);
        for (var level = 0; level < targets.DepthLevels.Length; level++) {
            BeginWrite(commandBuffer, targets.Depth, level);
            if (level == 0)
                depth!.Dispatch(commandBuffer, 0, uniforms, extent);
            else
                reduce!.Dispatch(commandBuffer, level - 1, uniforms, targets.LevelExtent(level));
            EndWrite(commandBuffer, targets.Depth, level);
        }

        BeginWrite(commandBuffer, targets.Working, 0);
        evaluate!.Dispatch(commandBuffer, 0, uniforms, extent);
        EndWrite(commandBuffer, targets.Working, 0);

        BeginWrite(commandBuffer, targets.Visibility, 0);
        denoise!.Dispatch(commandBuffer, 0, uniforms, extent);
        EndWrite(commandBuffer, targets.Visibility, 0);
        targets.Initialized = true;
    }

    private void BeginWrite(CommandBuffer commandBuffer, Image image, int level) =>
        Transition(commandBuffer, image, level,
            targets.Initialized ? ImageLayout.ShaderReadOnlyOptimal : ImageLayout.Undefined, ImageLayout.General,
            targets.Initialized ? PipelineStageFlags.ComputeShaderBit : PipelineStageFlags.TopOfPipeBit,
            targets.Initialized ? AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit : AccessFlags.None,
            AccessFlags.ShaderWriteBit);

    private void EndWrite(CommandBuffer commandBuffer, Image image, int level) =>
        Transition(commandBuffer, image, level, ImageLayout.General, ImageLayout.ShaderReadOnlyOptimal,
            PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderWriteBit, AccessFlags.ShaderReadBit);

    private void Transition(CommandBuffer commandBuffer, Image image, int level, ImageLayout oldLayout,
        ImageLayout newLayout, PipelineStageFlags sourceStage, AccessFlags sourceAccess, AccessFlags destinationAccess)
    {
        var barrier = new ImageMemoryBarrier {
            SType = StructureType.ImageMemoryBarrier,
            OldLayout = oldLayout,
            NewLayout = newLayout,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
            DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            Image = image,
            SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, (uint)level, 1, 0, 1),
            SrcAccessMask = sourceAccess,
            DstAccessMask = destinationAccess,
        };
        context.Api.CmdPipelineBarrier(commandBuffer, sourceStage, PipelineStageFlags.ComputeShaderBit,
            0, 0, null, 0, null, 1, &barrier);
    }

    public void Dispose()
    {
        denoise?.Dispose();
        evaluate?.Dispose();
        reduce?.Dispose();
        depth?.Dispose();
    }
}