using RCT3D.Render.Paths;
using RCT3D.Render.Paths.Meshing;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Terrain;
using Silk.NET.Vulkan;
using System.Runtime.InteropServices;

namespace RCT3D.Render.Shaders;

internal sealed unsafe class ShadowGraphicsResources : IDisposable
{
    private readonly VulkanDeviceContext _context;

    private bool _disposed;

    public PipelineLayout PipelineLayout { get; private set; }
    public PipelineLayout PathStructurePipelineLayout { get; private set; }
    public Pipeline PathStructurePipeline { get; private set; }
    public Pipeline TerrainPipeline { get; private set; }
    public Pipeline TrackPipeline { get; private set; }
    public Pipeline ModelPipeline { get; private set; }
    public Pipeline VegetationPipeline { get; private set; }
    public Pipeline WeatherPathStructurePipeline { get; private set; }
    public Pipeline WeatherTerrainPipeline { get; private set; }
    public Pipeline WeatherTrackPipeline { get; private set; }
    public Pipeline WeatherWaterPipeline { get; private set; }
    public Pipeline WeatherModelPipeline { get; private set; }
    public Pipeline WeatherVegetationPipeline { get; private set; }


    public ShadowGraphicsResources(VulkanDeviceContext context, RenderPass renderPass, DescriptorSetLayout uniformDescriptorSetLayout,
        DescriptorSetLayout modelTextureDescriptorSetLayout, DescriptorSetLayout modelSamplerDescriptorSetLayout,
        DescriptorSetLayout pathTextureDescriptorSetLayout)
    {
        _context = context;

        try {
            CreatePipelineLayout(uniformDescriptorSetLayout, modelTextureDescriptorSetLayout, modelSamplerDescriptorSetLayout);
            CreatePathStructureLayout(uniformDescriptorSetLayout, pathTextureDescriptorSetLayout);
            CreatePipelines(renderPass);
        }
        catch {
            Dispose();
            throw;
        }
    }

    private void CreatePipelineLayout(DescriptorSetLayout uniformDescriptorSetLayout, DescriptorSetLayout modelTextureDescriptorSetLayout,
        DescriptorSetLayout modelSamplerDescriptorSetLayout)
    {
        var descriptorLayouts = stackalloc DescriptorSetLayout[3];
        descriptorLayouts[0] = uniformDescriptorSetLayout;
        descriptorLayouts[1] = modelTextureDescriptorSetLayout;
        descriptorLayouts[2] = modelSamplerDescriptorSetLayout;

        var pushConstantRange = new PushConstantRange {
            StageFlags = ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit,
            Offset = 0,
            Size = sizeof(uint) * 2
        };

        var createInfo = new PipelineLayoutCreateInfo {
            SType = StructureType.PipelineLayoutCreateInfo,
            SetLayoutCount = 3,
            PSetLayouts = descriptorLayouts,
            PushConstantRangeCount = 1,
            PPushConstantRanges = &pushConstantRange
        };

        Check(_context.Api.CreatePipelineLayout(_context.LogicalDevice, in createInfo, null, out var layout), "shadow pipeline layout");
        PipelineLayout = layout;
    }

    private void CreatePathStructureLayout(DescriptorSetLayout uniforms, DescriptorSetLayout textures)
    {
        var layouts = stackalloc DescriptorSetLayout[2] { uniforms, textures };
        var push = new PushConstantRange {
            StageFlags = ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit,
            Size = sizeof(uint) * 2
        };
        var info = new PipelineLayoutCreateInfo {
            SType = StructureType.PipelineLayoutCreateInfo,
            SetLayoutCount = 2,
            PSetLayouts = layouts,
            PushConstantRangeCount = 1,
            PPushConstantRanges = &push
        };
        Check(_context.Api.CreatePipelineLayout(_context.LogicalDevice, in info, null, out var layout), "path structure shadow layout");
        PathStructurePipelineLayout = layout;
    }

    private void CreatePipelines(RenderPass renderPass)
    {
        var meshShader = default(ShaderModule);
        var modelShader = default(ShaderModule);
        var modelFragmentShader = default(ShaderModule);
        var pathStructureVertexShader = default(ShaderModule);
        var pathStructureFragmentShader = default(ShaderModule);
        var vegetationVertexShader = default(ShaderModule);
        var vegetationFragmentShader = default(ShaderModule);

        try {
            meshShader = CreateVertexShader("mesh");
            modelShader = CreateShader("model.vert.spv");
            modelFragmentShader = CreateShader("model.frag.spv");
            pathStructureVertexShader = CreateShader("pathStructure.vert.spv");
            pathStructureFragmentShader = CreateShader("pathStructure.frag.spv");
            PathStructurePipeline = CreatePipeline(pathStructureVertexShader, renderPass, (uint)Marshal.SizeOf<PathStructureVertex>(), false,
                pathStructureFragmentShader, PathStructurePipelineLayout, true);
            WeatherPathStructurePipeline = CreatePipeline(pathStructureVertexShader, renderPass, (uint)Marshal.SizeOf<PathStructureVertex>(), false,
                pathStructureFragmentShader, PathStructurePipelineLayout, true, weather: true);
            TerrainPipeline = CreatePipeline(meshShader, renderPass, (uint)Marshal.SizeOf<TerrainVertex>(), false);
            WeatherTerrainPipeline = CreatePipeline(meshShader, renderPass, (uint)Marshal.SizeOf<TerrainVertex>(), false, weather: true);
            TrackPipeline = CreatePipeline(meshShader, renderPass, (uint)Marshal.SizeOf<TrackVertex>(), false);
            WeatherTrackPipeline = CreatePipeline(meshShader, renderPass, (uint)Marshal.SizeOf<TrackVertex>(), false, weather: true);
            WeatherWaterPipeline = CreatePipeline(meshShader, renderPass, (uint)Marshal.SizeOf<WaterVertex>(), false, weather: true);
            ModelPipeline = CreatePipeline(modelShader, renderPass, (uint)Marshal.SizeOf<ModelVertex>(), true, modelFragmentShader);
            WeatherModelPipeline = CreatePipeline(modelShader, renderPass, (uint)Marshal.SizeOf<ModelVertex>(), true, modelFragmentShader, weather: true);
            if (_context.SupportsPathTextureNonUniformIndexing) {
                vegetationVertexShader = CreateShader("vegetation.vert.spv");
                vegetationFragmentShader = CreateShader("vegetation.frag.spv");
                VegetationPipeline = CreatePipeline(vegetationVertexShader, renderPass, (uint)Marshal.SizeOf<ModelVertex>(), true,
                    vegetationFragmentShader, vegetation: true);
                WeatherVegetationPipeline = CreatePipeline(vegetationVertexShader, renderPass, (uint)Marshal.SizeOf<ModelVertex>(), true,
                    vegetationFragmentShader, vegetation: true, weather: true);
            }
        }
        finally {
            if (vegetationVertexShader.Handle != 0) _context.Api.DestroyShaderModule(_context.LogicalDevice, vegetationVertexShader, null);
            if (vegetationFragmentShader.Handle != 0) _context.Api.DestroyShaderModule(_context.LogicalDevice, vegetationFragmentShader, null);
            if (pathStructureVertexShader.Handle != 0) _context.Api.DestroyShaderModule(_context.LogicalDevice, pathStructureVertexShader, null);
            if (pathStructureFragmentShader.Handle != 0) _context.Api.DestroyShaderModule(_context.LogicalDevice, pathStructureFragmentShader, null);
            if (meshShader.Handle != 0) _context.Api.DestroyShaderModule(_context.LogicalDevice, meshShader, null);
            if (modelShader.Handle != 0) _context.Api.DestroyShaderModule(_context.LogicalDevice, modelShader, null);
            if (modelFragmentShader.Handle != 0) _context.Api.DestroyShaderModule(_context.LogicalDevice, modelFragmentShader, null);
        }
    }

    private ShaderModule CreateVertexShader(string shaderName)
        => CreateShader($"{shaderName}.vert.spv");

    private ShaderModule CreateShader(string fileName)
    {
        var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Shaders", "shadow", fileName);
        var shaderCode = _context.Shaders.Get(path);
        fixed (byte* codePointer = shaderCode) {
            var createInfo = new ShaderModuleCreateInfo {
                SType = StructureType.ShaderModuleCreateInfo,
                CodeSize = (nuint)shaderCode.Length,
                PCode = (uint*)codePointer
            };

            Check(_context.Api.CreateShaderModule(_context.LogicalDevice, in createInfo, null, out var shader), $"{fileName} shadow shader module");
            return shader;
        }
    }

    private Pipeline CreatePipeline(ShaderModule vertexShader, RenderPass renderPass, uint vertexStride, bool useInstances,
        ShaderModule fragmentShader = default, PipelineLayout pipelineLayout = default, bool pathStructure = false, bool vegetation = false, bool weather = false)
    {
        var bindings = useInstances
            ? new[] {
                new VertexInputBindingDescription { Binding = 0, Stride = vertexStride, InputRate = VertexInputRate.Vertex },
                new VertexInputBindingDescription { Binding = 1, Stride = vegetation ? (uint)Marshal.SizeOf<VegetationInstance>() : (uint)Marshal.SizeOf<ModelInstance>(), InputRate = VertexInputRate.Instance }
            }
            : new[] {
                new VertexInputBindingDescription { Binding = 0, Stride = vertexStride, InputRate = VertexInputRate.Vertex }
            };

        var attributes = useInstances
            ? new[] {
                new VertexInputAttributeDescription { Location = 0, Binding = 0, Format = Format.R32G32B32Sfloat, Offset = 0 },
                new VertexInputAttributeDescription { Location = 2, Binding = 0, Format = Format.R32G32Sfloat, Offset = (uint)Marshal.OffsetOf<ModelVertex>(nameof(ModelVertex.TextureCoordinate)) },
                new VertexInputAttributeDescription { Location = 3, Binding = 1, Format = Format.R32G32B32A32Sfloat, Offset = 0 },
                new VertexInputAttributeDescription { Location = 4, Binding = 1, Format = Format.R32G32B32A32Sfloat, Offset = 16 },
                new VertexInputAttributeDescription { Location = 5, Binding = 1, Format = Format.R32G32B32A32Sfloat, Offset = 32 },
                new VertexInputAttributeDescription { Location = 6, Binding = 1, Format = Format.R32G32B32A32Sfloat, Offset = 48 }
            }
            : pathStructure
            ? new[] {
                new VertexInputAttributeDescription { Location = 0, Binding = 0, Format = Format.R32G32B32Sfloat, Offset = (uint)Marshal.OffsetOf<PathStructureVertex>(nameof(PathStructureVertex.Position)) },
                new VertexInputAttributeDescription { Location = 2, Binding = 0, Format = Format.R32G32Sfloat, Offset = (uint)Marshal.OffsetOf<PathStructureVertex>(nameof(PathStructureVertex.TextureCoordinate)) },
                new VertexInputAttributeDescription { Location = 3, Binding = 0, Format = Format.R32Sfloat, Offset = (uint)Marshal.OffsetOf<PathStructureVertex>(nameof(PathStructureVertex.MaterialId)) }
            }
            : new[] {
                new VertexInputAttributeDescription { Location = 0, Binding = 0, Format = Format.R32G32B32Sfloat, Offset = 0 }
            };

        if (vegetation) {
            attributes = attributes.Concat(new[] {
                new VertexInputAttributeDescription { Location = 7, Binding = 1, Format = Format.R32G32B32A32Sfloat, Offset = (uint)Marshal.OffsetOf<VegetationInstance>(nameof(VegetationInstance.Dimensions)) },
                new VertexInputAttributeDescription { Location = 8, Binding = 1, Format = Format.R32G32B32A32Sfloat, Offset = (uint)Marshal.OffsetOf<VegetationInstance>(nameof(VegetationInstance.Texture)) }
            }).ToArray();
        }

        var stageName = Marshal.StringToHGlobalAnsi("main");

        try {
            var stages = fragmentShader.Handle == 0 ? new PipelineShaderStageCreateInfo[1] : new PipelineShaderStageCreateInfo[2];
            
            stages[0] = new PipelineShaderStageCreateInfo {
                SType = StructureType.PipelineShaderStageCreateInfo,
                Stage = ShaderStageFlags.VertexBit,
                Module = vertexShader,
                PName = (byte*)stageName
            };

            if (fragmentShader.Handle != 0) {
                stages[1] = new PipelineShaderStageCreateInfo {
                    SType = StructureType.PipelineShaderStageCreateInfo,
                    Stage = ShaderStageFlags.FragmentBit,
                    Module = fragmentShader,
                    PName = (byte*)stageName
                };
            }

            var vertexInput = new PipelineVertexInputStateCreateInfo {
                SType = StructureType.PipelineVertexInputStateCreateInfo,
                VertexBindingDescriptionCount = (uint)bindings.Length,
                VertexAttributeDescriptionCount = (uint)attributes.Length
            };

            var inputAssembly = new PipelineInputAssemblyStateCreateInfo {
                SType = StructureType.PipelineInputAssemblyStateCreateInfo,
                Topology = PrimitiveTopology.TriangleList
            };

            var viewport = new PipelineViewportStateCreateInfo {
                SType = StructureType.PipelineViewportStateCreateInfo,
                ViewportCount = 1,
                ScissorCount = 1
            };

            var rasterizer = new PipelineRasterizationStateCreateInfo {
                SType = StructureType.PipelineRasterizationStateCreateInfo,
                PolygonMode = PolygonMode.Fill,
                CullMode = weather ? CullModeFlags.None : CullModeFlags.BackBit,
                FrontFace = FrontFace.CounterClockwise,
                LineWidth = 1.0f
            };

            var multisampling = new PipelineMultisampleStateCreateInfo {
                SType = StructureType.PipelineMultisampleStateCreateInfo,
                RasterizationSamples = SampleCountFlags.Count1Bit
            };

            var depthStencil = new PipelineDepthStencilStateCreateInfo {
                SType = StructureType.PipelineDepthStencilStateCreateInfo,
                DepthTestEnable = true,
                DepthWriteEnable = true,
                DepthCompareOp = CompareOp.Less,
                MinDepthBounds = 0.0f,
                MaxDepthBounds = 1.0f
            };

            var colorBlend = new PipelineColorBlendStateCreateInfo {
                SType = StructureType.PipelineColorBlendStateCreateInfo
            };

            var dynamicStates = new[] { DynamicState.Viewport, DynamicState.Scissor };
            var dynamicState = new PipelineDynamicStateCreateInfo {
                SType = StructureType.PipelineDynamicStateCreateInfo,
                DynamicStateCount = (uint)dynamicStates.Length
            };

            var pipelineInfo = new GraphicsPipelineCreateInfo {
                SType = StructureType.GraphicsPipelineCreateInfo,
                StageCount = (uint)stages.Length,
                Layout = pipelineLayout.Handle != 0 ? pipelineLayout : PipelineLayout,
                RenderPass = renderPass,
                Subpass = 0,
                PVertexInputState = &vertexInput,
                PInputAssemblyState = &inputAssembly,
                PViewportState = &viewport,
                PRasterizationState = &rasterizer,
                PMultisampleState = &multisampling,
                PDepthStencilState = &depthStencil,
                PColorBlendState = &colorBlend,
                PDynamicState = &dynamicState
            };

            fixed (VertexInputBindingDescription* bindingsPointer = bindings)
            fixed (VertexInputAttributeDescription* attributesPointer = attributes)
            fixed (PipelineShaderStageCreateInfo* stagesPointer = stages)
            fixed (DynamicState* dynamicStatesPointer = dynamicStates) {
                vertexInput.PVertexBindingDescriptions = bindingsPointer;
                vertexInput.PVertexAttributeDescriptions = attributesPointer;
                dynamicState.PDynamicStates = dynamicStatesPointer;
                pipelineInfo.PStages = stagesPointer;
                Check(_context.Api.CreateGraphicsPipelines(_context.LogicalDevice, default, 1, in pipelineInfo, null, out var pipeline), "shadow graphics pipeline");
                return pipeline;
            }
        }
        finally {
            Marshal.FreeHGlobal(stageName);
        }
    }

    private static void Check(Result result, string operation)
    {
        if (result != Result.Success)
            throw new Exception($"Failed to create {operation}: {result}.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        var vk = _context.Api;
        var device = _context.LogicalDevice;
        if (PathStructurePipeline.Handle != 0) vk.DestroyPipeline(device, PathStructurePipeline, null);
        if (PathStructurePipelineLayout.Handle != 0) vk.DestroyPipelineLayout(device, PathStructurePipelineLayout, null);
        if (TerrainPipeline.Handle != 0) vk.DestroyPipeline(device, TerrainPipeline, null);
        if (TrackPipeline.Handle != 0) vk.DestroyPipeline(device, TrackPipeline, null);
        if (ModelPipeline.Handle != 0) vk.DestroyPipeline(device, ModelPipeline, null);
        if (VegetationPipeline.Handle != 0) vk.DestroyPipeline(device, VegetationPipeline, null);
        if (WeatherPathStructurePipeline.Handle != 0) vk.DestroyPipeline(device, WeatherPathStructurePipeline, null);
        if (WeatherTerrainPipeline.Handle != 0) vk.DestroyPipeline(device, WeatherTerrainPipeline, null);
        if (WeatherTrackPipeline.Handle != 0) vk.DestroyPipeline(device, WeatherTrackPipeline, null);
        if (WeatherWaterPipeline.Handle != 0) vk.DestroyPipeline(device, WeatherWaterPipeline, null);
        if (WeatherModelPipeline.Handle != 0) vk.DestroyPipeline(device, WeatherModelPipeline, null);
        if (WeatherVegetationPipeline.Handle != 0) vk.DestroyPipeline(device, WeatherVegetationPipeline, null);
        if (PipelineLayout.Handle != 0) vk.DestroyPipelineLayout(device, PipelineLayout, null);

        TerrainPipeline = default;
        TrackPipeline = default;
        ModelPipeline = default;
        VegetationPipeline = default;
        PipelineLayout = default;
    }
}
