using RCT3D.Render.Paths;
using RCT3D.Render.Terrain;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace RCT3D.Render;

internal sealed unsafe class ModelGraphicsResources : IDisposable
{
    private readonly VulkanDeviceContext _context;
    private readonly TerrainGraphicsResources _graphicsResources;
    private readonly TerrainGraphicsResources? _sharedPipeline;
    private readonly ModelTextureHeap _textureHeap;
    private readonly uint _baseTextureIndex;
    private readonly bool _usesRecolourMask;

    private ModelRegionRange[] regionBatches = [];
    private int regionBatchCount;

    public Pipeline Pipeline => (_sharedPipeline ?? _graphicsResources).Pipeline;
    public Pipeline WireframePipeline => (_sharedPipeline ?? _graphicsResources).WireframePipeline;
    public PipelineLayout PipelineLayout => (_sharedPipeline ?? _graphicsResources).PipelineLayout;
    public uint BaseTextureIndex => _baseTextureIndex;
    public uint MaterialPushConstant => _baseTextureIndex | (_usesRecolourMask ? 0x80000000u : 0u);
    public Buffer VertexBuffer => _graphicsResources.VertexBuffer;
    public Buffer IndexBuffer => _graphicsResources.IndexBuffer;
    public Buffer InstanceBuffer => _graphicsResources.InstanceBuffer;
    public uint IndexCount => _graphicsResources.IndexCount;
    public ReadOnlySpan<ModelRegionRange> RegionBatches => regionBatches.AsSpan(0, regionBatchCount);


    public ModelGraphicsResources(VulkanDeviceContext context, RenderPass renderPass, DescriptorSetLayout uniformDescriptorSetLayout,
        ImportedModelMaterial material, ModelTextureHeap textureHeap, bool isVehicle = false, bool createWireframePipeline = false,
        int instanceBufferCount = 1, bool isTranslucent = false)
    {
        _context = context;
        _textureHeap = textureHeap;
        _sharedPipeline = isTranslucent ? context.TerrainPipelines?.Get("scenery_translucent")
            : (isVehicle ? context.VehiclePipeline : context.ModelPipeline);
        if (_sharedPipeline is null)
            throw new InvalidOperationException("Shared model pipeline is not initialized.");
        _usesRecolourMask = material.RecolourMaskTexture is not null;

        var packedMaterial = ModelMaterialLibrary.FromImportedMaterial(material);
        _baseTextureIndex = textureHeap.AddMaterial(material, packedMaterial);

        _graphicsResources = new TerrainGraphicsResources(
            context,
            renderPass,
            uniformDescriptorSetLayout,
            MaterialTextureArrayData.FromModel(packedMaterial),
            useInstances: true,
            shaderNameOverride: Path.Combine("object", isTranslucent ? "scenery_translucent" : isVehicle ? "vehicle" : "model"),
            createWireframePipeline: createWireframePipeline,
            colorAttachmentCount: isTranslucent ? 1u : 4u,
            sharedModelMaterialDescriptorSetLayout: textureHeap.DescriptorSetLayout,
            sharedModelSamplerDescriptorSetLayout: textureHeap.SamplerDescriptorSetLayout,
            instanceBufferCount: instanceBufferCount,
            useVehicleMotion: isVehicle,
            forwardLightingLayout: isTranslucent ? context.WaterPipeline!.SkyDescriptorSetLayout : default);
    }

    public void CreatePipeline()
    {
        if (_sharedPipeline is null)
            _graphicsResources.CreatePipeline();
    }

    public void CreateTextureResources(CommandPool commandPool) { }

    public void UploadMesh(ImportedModelMesh mesh)
    {
        var vertices = new ModelVertex[mesh.Vertices.Length];

        for (var index = 0; index < vertices.Length; index++) {
            var vertex = mesh.Vertices[index];
            vertices[index] = new ModelVertex(vertex.Position, vertex.Normal, vertex.TextureCoordinate);
        }

        _graphicsResources.UploadModelMesh(vertices, mesh.Indices);
    }

    public void UploadInstances(ModelRegionBatch[] regions)
    {
        var totalInstances = 0;
        foreach (var region in regions)
            totalInstances = checked(totalInstances + region.Instances.Length);

        var instances = new ModelInstance[totalInstances];
        var uploadedRegions = new ModelRegionRange[regions.Length];
        var firstInstance = 0;

        for (var i = 0; i < regions.Length; i++) {
            var region = regions[i];
            region.Instances.CopyTo(instances, firstInstance);
            uploadedRegions[i] = new ModelRegionRange(region.Region, region.Bounds, checked((uint)firstInstance), region.InstanceCount);
            firstInstance += region.Instances.Length;
        }

        UploadInstances(instances, uploadedRegions);
    }

    public void UploadInstances(ReadOnlySpan<ModelInstance> instances, ReadOnlySpan<ModelRegionRange> regions, uint currentFrame = 0)
    {
        regionBatchCount = 0;
        if (instances.IsEmpty) return;

        if (regionBatches.Length < regions.Length)
            Array.Resize(ref regionBatches, Math.Max(regions.Length, regionBatches.Length * 2));

        _graphicsResources.UploadInstances(instances, currentFrame);
        regions.CopyTo(regionBatches);
        regionBatchCount = regions.Length;
    }

    public void ClearInstances() => regionBatchCount = 0;

    public void DrawInstanced(CommandBuffer commandBuffer, DescriptorSet uniformDescriptorSet, ModelRegionRange region, ref bool descriptorsBound, bool wireframe = false)
    {
        if (IndexCount == 0 || region.InstanceCount == 0) return;

        BindInstanced(commandBuffer, uniformDescriptorSet, ref descriptorsBound, wireframe);
        _context.Api.CmdDrawIndexed(commandBuffer, IndexCount, region.InstanceCount, 0, 0, region.FirstInstance);
    }

    public void DrawTranslucent(CommandBuffer commandBuffer, DescriptorSet uniformDescriptorSet, ModelRegionRange region, ref bool descriptorsBound, bool wireframe, bool pointLights)
    {
        if (IndexCount == 0 || region.InstanceCount == 0) return;
        BindInstanced(commandBuffer, uniformDescriptorSet, ref descriptorsBound, wireframe);
        if (!pointLights) {
            var graphics = _sharedPipeline ?? _graphicsResources;
            var pipeline = wireframe && graphics.WireframeWithoutPointLights.Handle != 0
                ? graphics.WireframeWithoutPointLights : graphics.PipelineWithoutPointLights;
            if (pipeline.Handle == 0) throw new InvalidOperationException("Translucent pipeline without point lights is unavailable.");
            _context.Api.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, pipeline);
        }
        _context.Api.CmdDrawIndexed(commandBuffer, IndexCount, region.InstanceCount, 0, 0, region.FirstInstance);
    }

    public void BindInstanced(CommandBuffer commandBuffer, DescriptorSet uniformDescriptorSet, ref bool descriptorsBound, bool wireframe = false)
    {
        var vk = _context.Api;
        var pipeline = wireframe && WireframePipeline.Handle != 0 ? WireframePipeline : Pipeline;
        vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, pipeline);

        if (!descriptorsBound) {
            var descriptorSets = stackalloc DescriptorSet[3];
            descriptorSets[0] = uniformDescriptorSet;
            descriptorSets[1] = _textureHeap.DescriptorSet;
            descriptorSets[2] = _textureHeap.SamplerDescriptorSet;
            vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, PipelineLayout, 0, 3, descriptorSets, 0, null);
            descriptorsBound = true;
        }

        var materialPushConstant = MaterialPushConstant;
        vk.CmdPushConstants(commandBuffer, PipelineLayout, ShaderStageFlags.FragmentBit, 0, sizeof(uint), &materialPushConstant);

        var vertexBuffers = stackalloc Buffer[2];
        vertexBuffers[0] = VertexBuffer;
        vertexBuffers[1] = InstanceBuffer;
        var offsets = stackalloc ulong[2];
        offsets[0] = 0;
        offsets[1] = 0;
        vk.CmdBindVertexBuffers(commandBuffer, 0, 2, vertexBuffers, offsets);
        vk.CmdBindIndexBuffer(commandBuffer, IndexBuffer, 0, IndexType.Uint32);
    }

    public void ClearMesh() => _graphicsResources.ClearMesh();

    public void DisposeMeshResources() => _graphicsResources.Dispose();

    public void Dispose() => _graphicsResources.Dispose();
}
