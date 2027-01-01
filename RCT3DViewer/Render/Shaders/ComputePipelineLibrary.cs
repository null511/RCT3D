using Silk.NET.Vulkan;

namespace RCT3D.Render.Shaders;

internal sealed class ComputePipelineLibrary : IDisposable
{
    private readonly Dictionary<string, ComputePassResources> pipelines = new(StringComparer.Ordinal);

    public ComputePipelineLibrary(VulkanDeviceContext context, DescriptorSetLayout uniformLayout)
    {
        try {
            Add(context, uniformLayout, "pre/sky_transmit", 0, 1);
            Add(context, uniformLayout, "pre/sky_multiscatter", 1, 1);
            Add(context, uniformLayout, "pre/sky_view", 2, 1);
            Add(context, uniformLayout, "pre/sky_irradiance", 3, 1);
            if (context.SupportsSsao) {
                Add(context, uniformLayout, "post/ssao_depth", 2, 1);
                Add(context, uniformLayout, "post/ssao_reduce", 1, 1);
                Add(context, uniformLayout, "post/ssao_evaluate", 2, 1);
                Add(context, uniformLayout, "post/ssao_denoise", 1, 1);
            }
            Add(context, uniformLayout, "post/composite", 9, 1, true);
            Add(context, uniformLayout, "post/volumetric", 9, 1, true);
            Add(context, uniformLayout, "post/rain_blur", 1, 1);
            Add(context, uniformLayout, "post/taa_resolve", 4, 2);
            Add(context, uniformLayout, "post/taa_sharpen", 1, 1);
            Add(context, uniformLayout, "post/bloom_down", 1, 1);
            Add(context, uniformLayout, "post/bloom_up", 1, 1);
            Add(context, uniformLayout, "post/bloom_composite", 2, 1);
            Add(context, uniformLayout, "post/tonemap", 1, 1);
            Add(context, uniformLayout, "post/debug", 5, 1);
        }
        catch {
            Dispose();
            throw;
        }
    }

    public ComputePipelineLibrary(VulkanDeviceContext context, DescriptorSetLayout uniformLayout, bool workshop)
    {
        if (!workshop) throw new ArgumentException("This constructor is for the Workshop preview.", nameof(workshop));
        try {
            if (context.SupportsSsao) {
                Add(context, uniformLayout, "post/ssao_depth", 2, 1);
                Add(context, uniformLayout, "post/ssao_reduce", 1, 1);
                Add(context, uniformLayout, "post/ssao_evaluate", 2, 1);
                Add(context, uniformLayout, "post/ssao_denoise", 1, 1);
            }
            Add(context, uniformLayout, "post/workshop_lighting", 5, 1);
            Add(context, uniformLayout, "post/taa_resolve", 4, 2);
            Add(context, uniformLayout, "post/tonemap", 1, 1);
        }
        catch {
            Dispose();
            throw;
        }
    }

    private void Add(VulkanDeviceContext context, DescriptorSetLayout uniformLayout, string name, int sampledImages, int storageImages, bool comparisonSampler = false)
    {
        var pipeline = new ComputePassResources(context, name, uniformLayout, sampledImages, storageImages, comparisonSampler);
        pipelines.Add(name, pipeline);
    }

    public ComputePassResources Get(string name, int sampledImages, int storageImages, bool comparisonSampler)
    {
        if (!pipelines.TryGetValue(name, out var pipeline))
            throw new InvalidOperationException($"No shared compute pipeline exists for '{name}'.");

        if (!pipeline.MatchesLayout(sampledImages, storageImages, comparisonSampler))
            throw new InvalidOperationException($"Descriptor bindings do not match the shared compute pipeline '{name}'.");

        return pipeline;
    }

    public void Dispose()
    {
        foreach (var pipeline in pipelines.Values)
            pipeline.Dispose();

        pipelines.Clear();
    }
}
