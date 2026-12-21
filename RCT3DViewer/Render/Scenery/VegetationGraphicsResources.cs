using RCT3D.Render.Buffers;
using RCT3D.Render.Paths;
using RCT3D.Render.Terrain;
using RCT3D.Render.Shaders;
using Silk.NET.Vulkan;
using System.Numerics;
using System.Runtime.InteropServices;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace RCT3D.Render.Scenery;

internal sealed unsafe class VegetationGraphicsResources : IDisposable
{
    private readonly VulkanDeviceContext context;
    private readonly ModelTextureHeap textureHeap;
    private readonly TerrainGraphicsResources graphics;
    private readonly IndexedIndirectBuffer indirect;
    private DrawIndexedIndirectCommand[] commands = [];

    public ModelRegionRange[] Regions { get; }

    public VegetationGraphicsResources(VulkanDeviceContext context, RenderPass renderPass, DescriptorSetLayout uniforms,
        ModelTextureHeap textureHeap, TreeSceneryBatch[] batches)
    {
        if (batches.Length == 0) throw new ArgumentException("Vegetation batches must not be empty.", nameof(batches));
        this.context = context;
        this.textureHeap = textureHeap;
        indirect = new IndexedIndirectBuffer(context);
        var firstMaterial = ModelMaterialLibrary.FromImportedMaterial(batches[0].Material);
        graphics = new TerrainGraphicsResources(context, renderPass, uniforms, MaterialTextureArrayData.FromModel(firstMaterial),
            useInstances: true, shaderNameOverride: Path.Combine("object", "vegetation"), createWireframePipeline: true,
            sharedModelMaterialDescriptorSetLayout: textureHeap.DescriptorSetLayout,
            sharedModelSamplerDescriptorSetLayout: textureHeap.SamplerDescriptorSetLayout,
            useVegetationInstanceData: true);

        try {
            graphics.CreatePipeline();
            var mesh = batches[0].Mesh;
            var texture = batches[0].Material.BaseColorTexture ?? throw new InvalidDataException("Vegetation texture is missing.");
            var halfWidth = texture.Width * 0.25f * VegetationBuilder.PixelToWorld;
            if (mesh.Vertices.Length != 16 || mesh.Indices.Length != 24)
                throw new InvalidDataException("Unexpected fallback vegetation mesh topology.");
            var vertices = new ModelVertex[mesh.Vertices.Length];
            for (var i = 0; i < vertices.Length; i++) {
                var vertex = mesh.Vertices[i];
                var corner = i % 4;
                var right = corner == 1 || corner == 2;
                if (i % 8 >= 4) right = !right;
                var u = (i >= 8 ? 0.5f : 0) + (right ? 0.5f : 0);
                vertices[i] = new ModelVertex(
                    new Vector3(vertex.Position.X / halfWidth, corner >= 2 ? 1 : 0, vertex.Position.Z / halfWidth),
                    vertex.Normal, new Vector2(u, corner >= 2 ? 0 : 1));
            }
            graphics.UploadModelMesh(vertices, mesh.Indices);

            var regions = new Dictionary<RenderRegionCoordinate, RegionBuilder>();
            foreach (var batch in batches) {
                var image = batch.Material.BaseColorTexture ?? throw new InvalidDataException("Vegetation texture is missing.");
                var materialIndex = textureHeap.AddMaterial(ModelMaterialLibrary.FromImportedMaterial(batch.Material));
                var dimensions = new Vector4(image.Width * 0.25f * VegetationBuilder.PixelToWorld,
                    image.Height * VegetationBuilder.PixelToWorld, 0.5f / image.Width, 0.5f / image.Height);
                foreach (var region in batch.Regions) {
                    if (!regions.TryGetValue(region.Region, out var builder)) {
                        builder = new RegionBuilder(region.Bounds);
                        regions.Add(region.Region, builder);
                    }
                    else builder.Bounds = builder.Bounds.Encapsulate(region.Bounds);
                    builder.MaterialSlots.Add(materialIndex);
                    foreach (var source in region.Instances) {
                        builder.Instances.Add(new VegetationInstance(
                            source.Transform,
                            dimensions,
                            new Vector4(materialIndex, batch.Mesh.Vertices[0].Position.Y, 0, 0)));
                    }
                }
            }
            var instances = new List<VegetationInstance>();
            var ranges = new List<ModelRegionRange>();
            MaterialSlotsByRegion = new Dictionary<RenderRegionCoordinate, uint[]>();
            foreach (var (coordinate, region) in regions) {
                ranges.Add(new ModelRegionRange(coordinate, region.Bounds, checked((uint)instances.Count), checked((uint)region.Instances.Count)));
                instances.AddRange(region.Instances);
                MaterialSlotsByRegion.Add(coordinate, region.MaterialSlots.ToArray());
            }
            Regions = ranges.ToArray();
            graphics.UploadInstances(CollectionsMarshal.AsSpan(instances));
        }
        catch {
            Dispose();
            throw;
        }
    }

    private Dictionary<RenderRegionCoordinate, uint[]> MaterialSlotsByRegion { get; } = new();

    public void DrawWeatherDepth(CommandBuffer commandBuffer, ReadOnlySpan<ParkRenderRegion> regions, Pipeline pipeline,
        PipelineLayout layout)
    {
        var vk = context.Api;
        vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, pipeline);
        var push = stackalloc uint[2] { 0, WeatherGraphicsResources.DepthPassIndex };
        vk.CmdPushConstants(commandBuffer, layout, ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit, 0, 2 * sizeof(uint), push);
        var buffers = stackalloc Buffer[2] { graphics.VertexBuffer, graphics.InstanceBuffer };
        var offsets = stackalloc ulong[2];
        vk.CmdBindVertexBuffers(commandBuffer, 0, 2, buffers, offsets);
        vk.CmdBindIndexBuffer(commandBuffer, graphics.IndexBuffer, 0, IndexType.Uint32);
        foreach (var region in regions) {
            if (!region.WeatherVisible || region.Vegetation is not { InstanceCount: > 0 } batch) continue;
            vk.CmdDrawIndexed(commandBuffer, graphics.IndexCount, batch.InstanceCount, 0, 0, batch.FirstInstance);
        }
    }

    public uint Draw(CommandBuffer commandBuffer, uint currentFrame, ReadOnlySpan<ParkRenderRegion> regions,
        RendererFrameProfile profile, DescriptorSet uniformDescriptorSet, Pipeline shadowPipeline = default, int cascade = -1, bool wireframe = false)
    {
        if (commands.Length < regions.Length) Array.Resize(ref commands, regions.Length);
        var count = 0;
        foreach (var region in regions) {
            if (!(cascade < 0 ? region.CameraVisible : region.ShadowVisible) || !region.SceneryInRange || region.Vegetation is not { } batch)
                continue;
            commands[count++] = new DrawIndexedIndirectCommand {
                IndexCount = graphics.IndexCount, InstanceCount = batch.InstanceCount, FirstInstance = batch.FirstInstance
            };
            profile.CountDraw(RendererWorkCategory.Scenery, graphics.IndexCount, batch.InstanceCount);
            if (profile.Enabled)
                profile.CountVegetationMaterials(MaterialSlotsByRegion[region.Coordinate]);
        }
        if (count == 0) return 0;
        profile.CountVegetationBinding(this);
        var vk = context.Api;
        var pipeline = cascade < 0 ? (wireframe && graphics.WireframePipeline.Handle != 0 ? graphics.WireframePipeline : graphics.Pipeline) : shadowPipeline;
        vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, pipeline);
        if (cascade < 0) {
            var descriptorSets = stackalloc DescriptorSet[3] { uniformDescriptorSet, textureHeap.DescriptorSet, textureHeap.SamplerDescriptorSet };
            vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, graphics.PipelineLayout, 0, 3, descriptorSets, 0, null);
        }
        var buffers = stackalloc Buffer[2] { graphics.VertexBuffer, graphics.InstanceBuffer };
        var offsets = stackalloc ulong[2];
        offsets[0] = 0;
        offsets[1] = 0;
        vk.CmdBindVertexBuffers(commandBuffer, 0, 2, buffers, offsets);
        vk.CmdBindIndexBuffer(commandBuffer, graphics.IndexBuffer, 0, IndexType.Uint32);
        return indirect.DrawCommands(commandBuffer, currentFrame, commands.AsSpan(0, count), cascade);
    }

    public void Dispose()
    {
        indirect.Dispose();
        graphics.Dispose();
    }

    private sealed class RegionBuilder(AxisAlignedBounds bounds)
    {
        public AxisAlignedBounds Bounds = bounds;
        public List<VegetationInstance> Instances { get; } = [];
        public HashSet<uint> MaterialSlots { get; } = [];
    }
}
