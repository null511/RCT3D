using Silk.NET.Vulkan;

namespace RCT3D.Render.Terrain;

internal sealed class TerrainPipelineLibrary : IDisposable
{
    private readonly Dictionary<string, TerrainGraphicsResources> pipelines = new(StringComparer.Ordinal);

    public TerrainPipelineLibrary(VulkanDeviceContext context, RenderPass renderPass, DescriptorSetLayout uniforms, ModelTextureHeap modelTextures)
    {
        var materials = new MaterialTextureArrayData(1, 1, 1, [255, 255, 255, 255], [128, 128, 255, 255], [255, 0, 0, 0]);
        try {
            Add("terrain", new TerrainGraphicsResources(context, renderPass, uniforms, materials,
                shaderNameOverride: Path.Combine("object", "terrain"), createWireframePipeline: true));
            Add("pathStructure", new TerrainGraphicsResources(context, renderPass, uniforms, materials,
                shaderNameOverride: Path.Combine("object", "pathStructure"), createWireframePipeline: true, usePathStructureVertex: true));
            Add("track", new TerrainGraphicsResources(context, renderPass, uniforms, materials,
                shaderNameOverride: Path.Combine("object", "track"), createWireframePipeline: true, useTrackVertexColor: true));
            Add("vehiclePathDebug", new TerrainGraphicsResources(context, renderPass, uniforms, materials,
                shaderNameOverride: Path.Combine("object", "vehiclePathDebug"), useTrackVertexColor: true, topology: PrimitiveTopology.LineList));
            if (context.SupportsMultiDrawIndirect && context.SupportsIndirectFirstInstance && context.SupportsPathTextureNonUniformIndexing)
                Add("vegetation", new TerrainGraphicsResources(context, renderPass, uniforms, materials,
                    useInstances: true, shaderNameOverride: Path.Combine("object", "vegetation"), createWireframePipeline: true,
                    sharedModelMaterialDescriptorSetLayout: modelTextures.DescriptorSetLayout,
                    sharedModelSamplerDescriptorSetLayout: modelTextures.SamplerDescriptorSetLayout, useVegetationInstanceData: true));
            Add("scenery_translucent", new TerrainGraphicsResources(context, context.DeferredPasses.WaterRenderPass, uniforms, materials,
                useInstances: true, shaderNameOverride: Path.Combine("object", "scenery_translucent"), createWireframePipeline: true,
                colorAttachmentCount: 1, sharedModelMaterialDescriptorSetLayout: modelTextures.DescriptorSetLayout,
                sharedModelSamplerDescriptorSetLayout: modelTextures.SamplerDescriptorSetLayout,
                forwardLightingLayout: context.WaterPipeline!.SkyDescriptorSetLayout));
        }
        catch {
            Dispose();
            throw;
        }
    }

    private void Add(string name, TerrainGraphicsResources resources)
    {
        try {
            resources.CreatePipeline();
            pipelines.Add(name, resources);
        }
        catch {
            resources.Dispose();
            throw;
        }
    }

    public TerrainGraphicsResources Get(string shaderName)
    {
        if (!pipelines.TryGetValue(shaderName, out var pipeline))
            throw new InvalidOperationException($"No shared terrain pipeline exists for '{shaderName}'.");
        return pipeline;
    }

    public void Dispose()
    {
        foreach (var pipeline in pipelines.Values)
            pipeline.Dispose();
        pipelines.Clear();
    }
}
