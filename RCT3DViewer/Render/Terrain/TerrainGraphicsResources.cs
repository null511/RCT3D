using RCT3D.Render.Paths;
using RCT3D.Render.Paths.Meshing;
using RCT3D.Render.Rides.Entrances;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Shaders;
using Serilog;
using ShaderDefinitions.Internal;
using Silk.NET.Vulkan;
using System.Numerics;
using System.Runtime.InteropServices;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace RCT3D.Render.Terrain;

internal sealed unsafe class TerrainGraphicsResources(
    VulkanDeviceContext context,
    RenderPass renderPass,
    DescriptorSetLayout uniformDescriptorSetLayout,
    MaterialTextureArrayData materials,
    bool useInstances = false,
    string shaderNameOverride = "",
    bool createWireframePipeline = false,
    uint colorAttachmentCount = 4,
    bool useTrackVertexColor = false,
    DescriptorSetLayout sharedModelMaterialDescriptorSetLayout = default,
    DescriptorSetLayout sharedModelSamplerDescriptorSetLayout = default,
    PrimitiveTopology topology = PrimitiveTopology.TriangleList,
    int instanceBufferCount = 1,
    bool useVehicleMotion = false,
    bool usePathStructureVertex = false,
    bool useVegetationInstanceData = false,
    DescriptorSetLayout forwardLightingLayout = default) : IDisposable
{
    private readonly DescriptorSetLayout _sharedModelMaterialDescriptorSetLayout = sharedModelMaterialDescriptorSetLayout;
    private readonly DescriptorSetLayout _sharedModelSamplerDescriptorSetLayout = sharedModelSamplerDescriptorSetLayout;
    private readonly PipelineConfiguration _pipelineConfiguration = new(
        renderPass.Handle, uniformDescriptorSetLayout.Handle, useInstances, shaderNameOverride, createWireframePipeline,
        colorAttachmentCount, useTrackVertexColor, sharedModelMaterialDescriptorSetLayout.Handle,
        sharedModelSamplerDescriptorSetLayout.Handle, topology, useVehicleMotion, usePathStructureVertex,
        useVegetationInstanceData, !useTrackVertexColor && sharedModelMaterialDescriptorSetLayout.Handle == 0 && materials.NormalPixels is not null,
        forwardLightingLayout.Handle);
    private readonly InstanceBufferResources[] _instanceBuffers = Enumerable.Range(0, instanceBufferCount)
        .Select(_ => new InstanceBufferResources()).ToArray();

    private CommandPool _commandPool;
    private DescriptorSetLayout _descriptorSetLayout;
    private DescriptorPool _descriptorPool;
    private Image _textureImage;
    private DeviceMemory _textureMemory;
    private ImageView _textureView;
    private Image _normalTextureImage;
    private DeviceMemory _normalTextureMemory;
    private ImageView _normalTextureView;
    private Image _specularTextureImage;
    private DeviceMemory _specularTextureMemory;
    private ImageView _specularTextureView;
    private Sampler _textureSampler;
    private Buffer _vertexBuffer;
    private DeviceMemory _vertexBufferMemory;
    private Buffer _indexBuffer;
    private DeviceMemory _indexBufferMemory;
    private int _currentInstanceBuffer;
    private bool ownsPipeline = true;
    private Dictionary<ShaderFeatures, (Pipeline Fill, Pipeline Wireframe)> translucentVariants = new();

    private readonly record struct PipelineConfiguration(ulong RenderPass, ulong UniformLayout, bool Instances, string Shader,
        bool Wireframe, uint ColorAttachments, bool TrackVertex, ulong ModelLayout, ulong SamplerLayout,
        PrimitiveTopology Topology, bool VehicleMotion, bool PathStructureVertex, bool VegetationInstance, bool NormalMaps,
        ulong ForwardLightingLayout);

    public PipelineLayout PipelineLayout { get; private set; }
    public Pipeline Pipeline { get; private set; }
    public Pipeline WireframePipeline { get; private set; }
    public DescriptorSet DescriptorSet { get; private set; }
    public DescriptorSetLayout TextureDescriptorSetLayout => _descriptorSetLayout;
    public Buffer VertexBuffer => _vertexBuffer;
    public Buffer IndexBuffer => _indexBuffer;
    public Buffer InstanceBuffer => _instanceBuffers[_currentInstanceBuffer].Buffer;
    public uint IndexCount { get; private set; }
    public bool UsesTrackVertexColor => useTrackVertexColor;


    public void CreatePipeline()
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        var shaderName = string.IsNullOrEmpty(shaderNameOverride) ? useInstances ? "model" : "terrain" : shaderNameOverride;
        if (context.TerrainPipelines is { } library) {
            var shared = library.Get(Path.GetFileName(shaderName));
            if (_pipelineConfiguration != shared._pipelineConfiguration)
                throw new InvalidOperationException($"Pipeline configuration does not match shared shader '{shaderName}'.");
            _descriptorSetLayout = shared._descriptorSetLayout;
            PipelineLayout = shared.PipelineLayout;
            Pipeline = shared.Pipeline;
            WireframePipeline = shared.WireframePipeline;
            translucentVariants = shared.translucentVariants;
            ownsPipeline = false;
            return;
        }

        var shaderPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Shaders", shaderName);
        var vertPath = $"{shaderPath}.vert.spv";
        var fragPath = $"{shaderPath}.frag.spv";

        using var modules = new GraphicsShaderModules(context, vertPath, fragPath);
        var vertStageInfo = new PipelineShaderStageCreateInfo {
            SType = StructureType.PipelineShaderStageCreateInfo,
            Stage = ShaderStageFlags.VertexBit,
            Module = modules.Vertex,
            PName = (byte*)modules.EntryPoint
        };

        var fragStageInfo = new PipelineShaderStageCreateInfo {
            SType = StructureType.PipelineShaderStageCreateInfo,
            Stage = ShaderStageFlags.FragmentBit,
            Module = modules.Fragment,
            PName = (byte*)modules.EntryPoint
        };

        var shaderStages = new[] { vertStageInfo, fragStageInfo };

        var vertexStride = useInstances
            ? Marshal.SizeOf<ModelVertex>()
            : useTrackVertexColor ? Marshal.SizeOf<TrackVertex>()
            : usePathStructureVertex ? Marshal.SizeOf<PathStructureVertex>() : Marshal.SizeOf<TerrainVertex>();
        var bindingDescriptions = new List<VertexInputBindingDescription> {
            new() {
                Binding = 0,
                Stride = (uint)vertexStride,
                InputRate = VertexInputRate.Vertex
            }
        };

        var attributeDescriptions = useInstances
            ? new List<VertexInputAttributeDescription> {
                new() { Binding = 0, Location = 0, Format = Format.R32G32B32Sfloat, Offset = (uint)Marshal.OffsetOf<ModelVertex>(nameof(ModelVertex.Position)) },
                new() { Binding = 0, Location = 1, Format = Format.R32G32B32Sfloat, Offset = (uint)Marshal.OffsetOf<ModelVertex>(nameof(ModelVertex.Normal)) },
                new() { Binding = 0, Location = 2, Format = Format.R32G32Sfloat, Offset = (uint)Marshal.OffsetOf<ModelVertex>(nameof(ModelVertex.TextureCoordinate)) }
            }
            : useTrackVertexColor
            ? new List<VertexInputAttributeDescription> {
                new() { Binding = 0, Location = 0, Format = Format.R32G32B32Sfloat, Offset = (uint)Marshal.OffsetOf<TrackVertex>(nameof(TrackVertex.Position)) },
                new() { Binding = 0, Location = 1, Format = Format.R32G32B32Sfloat, Offset = (uint)Marshal.OffsetOf<TrackVertex>(nameof(TrackVertex.Normal)) },
                new() { Binding = 0, Location = 2, Format = Format.R8G8B8A8Unorm, Offset = (uint)Marshal.OffsetOf<TrackVertex>(nameof(TrackVertex.Color)) },
                new() { Binding = 0, Location = 3, Format = Format.R8G8Unorm, Offset = (uint)Marshal.OffsetOf<TrackVertex>(nameof(TrackVertex.Roughness)) }
            }
            : usePathStructureVertex
            ? new List<VertexInputAttributeDescription> {
                new() { Binding = 0, Location = 0, Format = Format.R32G32B32Sfloat, Offset = (uint)Marshal.OffsetOf<PathStructureVertex>(nameof(PathStructureVertex.Position)) },
                new() { Binding = 0, Location = 1, Format = Format.R32G32B32Sfloat, Offset = (uint)Marshal.OffsetOf<PathStructureVertex>(nameof(PathStructureVertex.Normal)) },
                new() { Binding = 0, Location = 2, Format = Format.R32G32Sfloat, Offset = (uint)Marshal.OffsetOf<PathStructureVertex>(nameof(PathStructureVertex.TextureCoordinate)) },
                new() { Binding = 0, Location = 3, Format = Format.R32Sfloat, Offset = (uint)Marshal.OffsetOf<PathStructureVertex>(nameof(PathStructureVertex.MaterialId)) }
            }
            : new List<VertexInputAttributeDescription> {
                new() { Binding = 0, Location = 0, Format = Format.R32G32B32Sfloat, Offset = (uint)Marshal.OffsetOf<TerrainVertex>(nameof(TerrainVertex.Position)) },
                new() { Binding = 0, Location = 1, Format = Format.R32G32B32Sfloat, Offset = (uint)Marshal.OffsetOf<TerrainVertex>(nameof(TerrainVertex.Normal)) },
                new() { Binding = 0, Location = 2, Format = Format.R32G32Sfloat, Offset = (uint)Marshal.OffsetOf<TerrainVertex>(nameof(TerrainVertex.TextureCoordinate)) },
                new() { Binding = 0, Location = 3, Format = Format.R32Sfloat, Offset = (uint)Marshal.OffsetOf<TerrainVertex>(nameof(TerrainVertex.MaterialId)) },
                new() { Binding = 0, Location = 4, Format = Format.R8G8B8A8Unorm, Offset = (uint)Marshal.OffsetOf<TerrainVertex>(nameof(TerrainVertex.Tint)) }
            };

        if (useInstances) {
            var instanceStride = useVegetationInstanceData
                ? (uint)Marshal.SizeOf<VegetationInstance>()
                : (uint)Marshal.SizeOf<ModelInstance>();
            var matrixOffset = useVegetationInstanceData
                ? checked((uint)Marshal.OffsetOf<VegetationInstance>(nameof(VegetationInstance.Transform)).ToInt64())
                : checked((uint)Marshal.OffsetOf<ModelInstance>(nameof(ModelInstance.Transform)).ToInt64());

            bindingDescriptions.Add(new VertexInputBindingDescription {
                Binding = 1,
                Stride = instanceStride,
                InputRate = VertexInputRate.Instance
            });

            for (uint row = 0; row < 4; row++) {
                attributeDescriptions.Add(new VertexInputAttributeDescription {
                    Binding = 1,
                    Location = 3 + row,
                    Format = Format.R32G32B32A32Sfloat,
                    Offset = matrixOffset + row * (uint)Marshal.SizeOf<Vector4>()
                });
            }

            if (useVegetationInstanceData) {
                attributeDescriptions.Add(new VertexInputAttributeDescription {
                    Binding = 1,
                    Location = 7,
                    Format = Format.R32G32B32A32Sfloat,
                    Offset = (uint)Marshal.OffsetOf<VegetationInstance>(nameof(VegetationInstance.Dimensions))
                });
                attributeDescriptions.Add(new VertexInputAttributeDescription {
                    Binding = 1,
                    Location = 8,
                    Format = Format.R32G32B32A32Sfloat,
                    Offset = (uint)Marshal.OffsetOf<VegetationInstance>(nameof(VegetationInstance.Texture))
                });
            }
            else {
                attributeDescriptions.Add(new VertexInputAttributeDescription {
                    Binding = 1,
                    Location = 7,
                    Format = Format.R8G8B8A8Unorm,
                    Offset = (uint)Marshal.OffsetOf<ModelInstance>(nameof(ModelInstance.ColorBody))
                });
                attributeDescriptions.Add(new VertexInputAttributeDescription {
                    Binding = 1,
                    Location = 8,
                    Format = Format.R8G8B8A8Unorm,
                    Offset = (uint)Marshal.OffsetOf<ModelInstance>(nameof(ModelInstance.ColorTrim))
                });
                attributeDescriptions.Add(new VertexInputAttributeDescription {
                    Binding = 1,
                    Location = 14,
                    Format = Format.R8G8B8A8Unorm,
                    Offset = (uint)Marshal.OffsetOf<ModelInstance>(nameof(ModelInstance.ColorTertiary))
                });
            }

            if (useVehicleMotion) {
                var previousMatrixOffset = checked((uint)Marshal.OffsetOf<ModelInstance>(nameof(ModelInstance.PreviousTransform)).ToInt64());
                for (uint row = 0; row < 4; row++) {
                    attributeDescriptions.Add(new VertexInputAttributeDescription {
                        Binding = 1,
                        Location = 9 + row,
                        Format = Format.R32G32B32A32Sfloat,
                        Offset = previousMatrixOffset + row * (uint)Marshal.SizeOf<Vector4>()
                    });
                }

                attributeDescriptions.Add(new VertexInputAttributeDescription {
                    Binding = 1,
                    Location = 13,
                    Format = Format.R32Sfloat,
                    Offset = (uint)Marshal.OffsetOf<ModelInstance>(nameof(ModelInstance.MotionHistoryValid))
                });
            }
        }

        var vertexInputInfo = new PipelineVertexInputStateCreateInfo {
            SType = StructureType.PipelineVertexInputStateCreateInfo,
            VertexBindingDescriptionCount = (uint)bindingDescriptions.Count,
            VertexAttributeDescriptionCount = (uint)attributeDescriptions.Count,
        };

        var inputAssembly = new PipelineInputAssemblyStateCreateInfo {
            SType = StructureType.PipelineInputAssemblyStateCreateInfo,
            Topology = topology,
        };
        
        var viewportState = new PipelineViewportStateCreateInfo {
            SType = StructureType.PipelineViewportStateCreateInfo,
            ViewportCount = 1,
            ScissorCount = 1,
        };
        
        var dynamicStates = new[] {
            DynamicState.Viewport,
            DynamicState.Scissor,
        };

        var dynamicState = new PipelineDynamicStateCreateInfo {
            SType = StructureType.PipelineDynamicStateCreateInfo,
            DynamicStateCount = (uint)dynamicStates.Length
        };

        var rasterizer = new PipelineRasterizationStateCreateInfo {
            SType = StructureType.PipelineRasterizationStateCreateInfo,
            PolygonMode = PolygonMode.Fill,
            CullMode = topology == PrimitiveTopology.LineList ? CullModeFlags.None : CullModeFlags.BackBit,
            FrontFace = FrontFace.CounterClockwise,
            LineWidth = 1.0f,
        };
        
        var multisampling = new PipelineMultisampleStateCreateInfo {
            SType = StructureType.PipelineMultisampleStateCreateInfo,
            RasterizationSamples = SampleCountFlags.Count1Bit,
        };

        var depthStencil = new PipelineDepthStencilStateCreateInfo {
            SType = StructureType.PipelineDepthStencilStateCreateInfo,
            DepthTestEnable = true,
            DepthWriteEnable = true,
            DepthCompareOp = CompareOp.LessOrEqual,
            MinDepthBounds = 0.0f,
            MaxDepthBounds = 1.0f
        };

        // Every depth-winning G-buffer fragment must replace the motion marker, even for static geometry.
        var colorBlendAttachments = Enumerable.Repeat(new PipelineColorBlendAttachmentState {
            ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit | ColorComponentFlags.BBit | ColorComponentFlags.ABit,
            BlendEnable = false,
        }, checked((int)colorAttachmentCount)).ToArray();
        if (forwardLightingLayout.Handle != 0) {
            if (colorBlendAttachments.Length != 1)
                throw new InvalidOperationException("Forward scenery requires exactly one color attachment.");
            colorBlendAttachments[0] = new PipelineColorBlendAttachmentState {
                ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit | ColorComponentFlags.BBit,
                BlendEnable = true,
                SrcColorBlendFactor = BlendFactor.One,
                DstColorBlendFactor = BlendFactor.Src1Color,
                ColorBlendOp = BlendOp.Add,
                SrcAlphaBlendFactor = BlendFactor.One,
                DstAlphaBlendFactor = BlendFactor.Zero,
                AlphaBlendOp = BlendOp.Add
            };
        }

        var colorBlending = new PipelineColorBlendStateCreateInfo {
            SType = StructureType.PipelineColorBlendStateCreateInfo,
            AttachmentCount = (uint)colorBlendAttachments.Length,
        };

        var descriptorBindings = useTrackVertexColor || _sharedModelMaterialDescriptorSetLayout.Handle != 0
            ? Array.Empty<DescriptorSetLayoutBinding>()
            : materials.NormalPixels is null
            ? new DescriptorSetLayoutBinding[] {
                new() { Binding = 0, DescriptorType = DescriptorType.SampledImage, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit },
                new() { Binding = 1, DescriptorType = DescriptorType.Sampler, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit }
            }
            : new DescriptorSetLayoutBinding[] {
                new() { Binding = 0, DescriptorType = DescriptorType.SampledImage, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit },
                new() { Binding = 1, DescriptorType = DescriptorType.Sampler, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit },
                new() { Binding = 2, DescriptorType = DescriptorType.SampledImage, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit },
                new() { Binding = 3, DescriptorType = DescriptorType.SampledImage, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit }
            };

        fixed (DescriptorSetLayoutBinding* bindingsPointer = descriptorBindings) {
            var descriptorLayoutInfo = new DescriptorSetLayoutCreateInfo {
                SType = StructureType.DescriptorSetLayoutCreateInfo,
                BindingCount = (uint)descriptorBindings.Length,
                PBindings = bindingsPointer
            };

            if (vk.CreateDescriptorSetLayout(device, in descriptorLayoutInfo, null, out _descriptorSetLayout) != Result.Success)
                throw new Exception("Failed to create the terrain texture descriptor-set layout.");
        }

        var descriptorLayouts = useTrackVertexColor
            ? new[] { uniformDescriptorSetLayout }
            : forwardLightingLayout.Handle != 0
                ? new[] { uniformDescriptorSetLayout, _sharedModelMaterialDescriptorSetLayout, _sharedModelSamplerDescriptorSetLayout, forwardLightingLayout, context.WaterPipeline!.StaticLightDescriptorSetLayout }
            : _sharedModelMaterialDescriptorSetLayout.Handle != 0
                ? new[] { uniformDescriptorSetLayout, _sharedModelMaterialDescriptorSetLayout, _sharedModelSamplerDescriptorSetLayout }
                : new[] { uniformDescriptorSetLayout, _descriptorSetLayout };
        var pushConstantRange = new PushConstantRange {
            StageFlags = ShaderStageFlags.FragmentBit,
            Offset = 0,
            Size = sizeof(uint)
        };

        fixed (DescriptorSetLayout* descriptorLayoutsPointer = descriptorLayouts) {
            var pipelineLayoutInfo = new PipelineLayoutCreateInfo {
                SType = StructureType.PipelineLayoutCreateInfo,
                SetLayoutCount = (uint)descriptorLayouts.Length,
                PSetLayouts = descriptorLayoutsPointer,
                PushConstantRangeCount = _sharedModelMaterialDescriptorSetLayout.Handle != 0 ? 1u : 0u,
                PPushConstantRanges = _sharedModelMaterialDescriptorSetLayout.Handle != 0 ? &pushConstantRange : null
            };

            if (vk.CreatePipelineLayout(device, in pipelineLayoutInfo, null, out var pipelineLayout) != Result.Success)
                throw new InvalidOperationException("Failed to create graphics pipeline layout.");
            PipelineLayout = pipelineLayout;
        }

        var pipelineInfo = new GraphicsPipelineCreateInfo {
            SType = StructureType.GraphicsPipelineCreateInfo,
            StageCount = 2,
            Layout = PipelineLayout,
            RenderPass = renderPass,
            Subpass = 0,
            PVertexInputState = &vertexInputInfo,
            PInputAssemblyState = &inputAssembly,
            PViewportState = &viewportState,
            PRasterizationState = &rasterizer,
            PMultisampleState = &multisampling,
            PDepthStencilState = &depthStencil,
            PColorBlendState = &colorBlending,
            PDynamicState = &dynamicState
        };

        var bindingDescriptionArray = bindingDescriptions.ToArray();
        var attributeDescriptionArray = attributeDescriptions.ToArray();
        fixed (PipelineShaderStageCreateInfo* stagePointer = shaderStages)
        fixed (VertexInputBindingDescription* bindingPointer = bindingDescriptionArray)
        fixed (VertexInputAttributeDescription* attributePointer = attributeDescriptionArray)
        fixed (PipelineColorBlendAttachmentState* colorBlendPointer = colorBlendAttachments)
        fixed (DynamicState* dynamicStatesPointer = dynamicStates) {
            vertexInputInfo.PVertexBindingDescriptions = bindingPointer;
            vertexInputInfo.PVertexAttributeDescriptions = attributePointer;
            dynamicState.PDynamicStates = dynamicStatesPointer;
            colorBlending.PAttachments = colorBlendPointer;
            pipelineInfo.PStages = stagePointer;

            var result = vk.CreateGraphicsPipelines(device, default, 1, in pipelineInfo, null, out var pipeline);

            if (result != Result.Success || pipeline.Handle == 0UL)
                throw new Exception($"Failed to create graphics pipeline. VkResult={result}, pipelineHandle={pipeline.Handle}");

            Pipeline = pipeline;

            if (createWireframePipeline && context.SupportsWireframe) {
                rasterizer.PolygonMode = PolygonMode.Line;
                result = vk.CreateGraphicsPipelines(device, default, 1, in pipelineInfo, null, out var wireframePipeline);

                if (result != Result.Success || wireframePipeline.Handle == 0UL)
                    throw new Exception($"Failed to create wireframe graphics pipeline. VkResult={result}, pipelineHandle={wireframePipeline.Handle}");

                WireframePipeline = wireframePipeline;
            }

            if (forwardLightingLayout.Handle != 0) {
                var catalog = ShaderCatalog.Get("object/scenery_translucent", "frag");
                foreach (var features in catalog.Variants) {
                    if (features == catalog.Features) continue;
                    using var variantModules = new GraphicsShaderModules(context, vertPath, ShaderFile.GetVariant(catalog.Name, "frag", features));
                    stagePointer[1].Module = variantModules.Fragment;
                    rasterizer.PolygonMode = PolygonMode.Fill;
                    result = vk.CreateGraphicsPipelines(device, default, 1, in pipelineInfo, null, out var fill);
                    if (result != Result.Success || fill.Handle == 0)
                        throw new InvalidOperationException($"Failed to create translucent pipeline {features}: {result}.");
                    translucentVariants.Add(features, (fill, default));
                    if (createWireframePipeline && context.SupportsWireframe) {
                        rasterizer.PolygonMode = PolygonMode.Line;
                        result = vk.CreateGraphicsPipelines(device, default, 1, in pipelineInfo, null, out var wireframe);
                        if (result != Result.Success || wireframe.Handle == 0)
                            throw new InvalidOperationException($"Failed to create translucent wireframe pipeline {features}: {result}.");
                        translucentVariants[features] = (fill, wireframe);
                    }
                }
            }
        }
    }

    public Pipeline GetTranslucentPipeline(bool pointLights, bool shadows, bool wireframe)
    {
        var features = (pointLights ? ShaderFeatures.PointLights : ShaderFeatures.None)
            | (shadows ? ShaderFeatures.Shadows : ShaderFeatures.None);
        if (features == (ShaderFeatures.PointLights | ShaderFeatures.Shadows))
            return wireframe && WireframePipeline.Handle != 0 ? WireframePipeline : Pipeline;
        var variant = translucentVariants[features];
        return wireframe && variant.Wireframe.Handle != 0 ? variant.Wireframe : variant.Fill;
    }

    public void CreateTextureResources(CommandPool commandPool)
    {
        if (useTrackVertexColor || _sharedModelMaterialDescriptorSetLayout.Handle != 0)
            return;

        _commandPool = commandPool;

        var vk = context.Api;
        var device = context.LogicalDevice;
        var mipLevels = (uint)BitOperations.Log2((uint)Math.Max(materials.Width, materials.Height)) + 1;
        (_textureImage, _textureMemory, _textureView) = CreateTextureArray(materials.BaseColorPixels, Format.R8G8B8A8Srgb, mipLevels, "base");
        if (materials.NormalPixels is { } normalPixels && materials.SpecularPixels is { } specularPixels) {
            (_normalTextureImage, _normalTextureMemory, _normalTextureView) = CreateTextureArray(normalPixels, Format.R8G8B8A8Unorm, mipLevels, "normal/AO");
            (_specularTextureImage, _specularTextureMemory, _specularTextureView) = CreateTextureArray(specularPixels, Format.R8G8B8A8Unorm, mipLevels, "specular");
        }

        var samplerInfo = new SamplerCreateInfo {
            SType = StructureType.SamplerCreateInfo,
            MagFilter = Filter.Nearest,
            MinFilter = Filter.Nearest,
            MipmapMode = SamplerMipmapMode.Nearest,
            AddressModeU = SamplerAddressMode.Repeat,
            AddressModeV = SamplerAddressMode.Repeat,
            AddressModeW = SamplerAddressMode.Repeat,
            MaxAnisotropy = 1,
            MinLod = 0,
            MaxLod = mipLevels - 1,
            BorderColor = BorderColor.IntOpaqueBlack
        };

        if (vk.CreateSampler(device, in samplerInfo, null, out _textureSampler) != Result.Success)
            throw new Exception("Failed to create terrain texture sampler.");

        var poolSizes = new DescriptorPoolSize[] {
            new() { Type = DescriptorType.SampledImage, DescriptorCount = materials.NormalPixels is null ? 1u : 3u },
            new() { Type = DescriptorType.Sampler, DescriptorCount = 1 }
        };

        fixed (DescriptorPoolSize* poolSizesPointer = poolSizes) {
            var poolInfo = new DescriptorPoolCreateInfo {
                SType = StructureType.DescriptorPoolCreateInfo,
                MaxSets = 1,
                PoolSizeCount = (uint)poolSizes.Length,
                PPoolSizes = poolSizesPointer
            };

            if (vk.CreateDescriptorPool(device, in poolInfo, null, out _descriptorPool) != Result.Success)
                throw new Exception("Failed to create terrain texture descriptor pool.");
        }

        var setLayout = _descriptorSetLayout;
        var setInfo = new DescriptorSetAllocateInfo {
            SType = StructureType.DescriptorSetAllocateInfo,
            DescriptorPool = _descriptorPool,
            DescriptorSetCount = 1,
            PSetLayouts = &setLayout
        };

        if (vk.AllocateDescriptorSets(device, in setInfo, out var descriptorSet) != Result.Success)
            throw new Exception("Failed to allocate terrain texture descriptor set.");

        DescriptorSet = descriptorSet;

        var baseImageDescriptor = new DescriptorImageInfo {
            ImageView = _textureView,
            ImageLayout = ImageLayout.ShaderReadOnlyOptimal,
        };

        var samplerDescriptor = new DescriptorImageInfo {
            Sampler = _textureSampler,
        };

        var writes = materials.NormalPixels is null
            ? new WriteDescriptorSet[] {
                new() { SType = StructureType.WriteDescriptorSet, DstSet = DescriptorSet, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage },
                new() { SType = StructureType.WriteDescriptorSet, DstSet = DescriptorSet, DstBinding = 1, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler }
            }
            : new WriteDescriptorSet[] {
                new() { SType = StructureType.WriteDescriptorSet, DstSet = DescriptorSet, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage },
                new() { SType = StructureType.WriteDescriptorSet, DstSet = DescriptorSet, DstBinding = 1, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler },
                new() { SType = StructureType.WriteDescriptorSet, DstSet = DescriptorSet, DstBinding = 2, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage },
                new() { SType = StructureType.WriteDescriptorSet, DstSet = DescriptorSet, DstBinding = 3, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage }
            };

        fixed (WriteDescriptorSet* writesPointer = writes) {
            writes[0].PImageInfo = &baseImageDescriptor;
            writes[1].PImageInfo = &samplerDescriptor;
            if (writes.Length > 2) {
                var normalImageDescriptor = new DescriptorImageInfo {
                    ImageView = _normalTextureView,
                    ImageLayout = ImageLayout.ShaderReadOnlyOptimal,
                };
                var specularImageDescriptor = new DescriptorImageInfo {
                    ImageView = _specularTextureView,
                    ImageLayout = ImageLayout.ShaderReadOnlyOptimal,
                };
                writes[2].PImageInfo = &normalImageDescriptor;
                writes[3].PImageInfo = &specularImageDescriptor;
            }
            vk.UpdateDescriptorSets(device, (uint)writes.Length, writesPointer, 0, null);
        }
    }

    private (Image Image, DeviceMemory Memory, ImageView View) CreateTextureArray(
        byte[] pixels, Format format, uint mipLevels, string mapName)
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        var layerBytes = checked((ulong)materials.Width * (ulong)materials.Height * 4);
        var textureBytes = checked(layerBytes * (ulong)materials.LayerCount);
        Buffer stagingBuffer = default;
        DeviceMemory stagingMemory = default;
        Image image = default;
        DeviceMemory memory = default;
        ImageView view = default;

        try {
            vk.GetPhysicalDeviceFormatProperties(context.PhysicalDevice, format, out var formatProperties);
            var requiredFormatFeatures = FormatFeatureFlags.SampledImageBit;
            if (mipLevels > 1)
                requiredFormatFeatures |= FormatFeatureFlags.BlitSrcBit
                    | FormatFeatureFlags.BlitDstBit
                    | FormatFeatureFlags.SampledImageFilterLinearBit;
            if ((formatProperties.OptimalTilingFeatures & requiredFormatFeatures) != requiredFormatFeatures)
                throw new NotSupportedException($"The Vulkan device does not support sampled, linearly filtered blits for {format} {mapName} textures.");

            AllocateBuffer(textureBytes, BufferUsageFlags.TransferSrcBit,
                MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit, out stagingBuffer, out stagingMemory);

            void* mapped;
            if (vk.MapMemory(device, stagingMemory, 0, textureBytes, 0, &mapped) != Result.Success)
                throw new Exception($"Failed to map terrain {mapName} texture staging memory.");

            Marshal.Copy(pixels, 0, (IntPtr)mapped, pixels.Length);
            vk.UnmapMemory(device, stagingMemory);

            ImageCreateInfo imageInfo = new() {
                SType = StructureType.ImageCreateInfo,
                ImageType = ImageType.Type2D,
                Format = format,
                Extent = new Extent3D((uint)materials.Width, (uint)materials.Height, 1),
                MipLevels = mipLevels,
                ArrayLayers = (uint)materials.LayerCount,
                Samples = SampleCountFlags.Count1Bit,
                Tiling = ImageTiling.Optimal,
                Usage = ImageUsageFlags.TransferSrcBit | ImageUsageFlags.TransferDstBit | ImageUsageFlags.SampledBit,
                SharingMode = SharingMode.Exclusive,
                InitialLayout = ImageLayout.Undefined
            };

            if (vk.CreateImage(device, ref imageInfo, null, out image) != Result.Success)
                throw new Exception($"Failed to create terrain {mapName} texture array image.");

            vk.GetImageMemoryRequirements(device, image, out var requirements);
            MemoryAllocateInfo allocationInfo = new() {
                SType = StructureType.MemoryAllocateInfo,
                AllocationSize = requirements.Size,
                MemoryTypeIndex = context.FindMemoryType(requirements.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit)
            };

            if (vk.AllocateMemory(device, ref allocationInfo, null, out memory) != Result.Success)
                throw new Exception($"Failed to allocate terrain {mapName} texture array memory.");

            if (vk.BindImageMemory(device, image, memory, 0) != Result.Success)
                throw new Exception($"Failed to bind terrain {mapName} texture array memory.");

            var regions = new BufferImageCopy[materials.LayerCount];
            for (uint layer = 0; layer < regions.Length; layer++) {
                regions[layer] = new BufferImageCopy {
                    BufferOffset = layerBytes * layer,
                    ImageSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, layer, 1),
                    ImageExtent = new Extent3D((uint)materials.Width, (uint)materials.Height, 1)
                };
            }

            UploadTextureArray(image, stagingBuffer, regions, mipLevels);

            var viewInfo = new ImageViewCreateInfo {
                SType = StructureType.ImageViewCreateInfo,
                Image = image,
                ViewType = ImageViewType.Type2DArray,
                Format = format,
                SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, mipLevels, 0, (uint)materials.LayerCount)
            };

            if (vk.CreateImageView(device, in viewInfo, null, out view) != Result.Success)
                throw new Exception($"Failed to create terrain {mapName} texture array view.");

            return (image, memory, view);
        }
        catch {
            if (view.Handle != 0)
                vk.DestroyImageView(device, view, null);
            if (image.Handle != 0)
                vk.DestroyImage(device, image, null);
            if (memory.Handle != 0)
                vk.FreeMemory(device, memory, null);
            throw;
        }
        finally {
            if (stagingBuffer.Handle != 0)
                vk.DestroyBuffer(device, stagingBuffer, null);
            if (stagingMemory.Handle != 0)
                vk.FreeMemory(device, stagingMemory, null);
        }
    }

    public void UploadMesh(TerrainMeshData mesh)
    {
        UploadMesh(mesh.Vertices, mesh.Indices);

        if (mesh.Vertices.Length > 0) {
            var vertex = mesh.Vertices[0];
            Log.Debug("Uploaded terrain mesh vertices={VertexCount}, indices={IndexCount}, first position=({X:F2}, {Y:F2}, {Z:F2})",
                mesh.Vertices.Length, mesh.Indices.Length, vertex.Position.X, vertex.Position.Y, vertex.Position.Z);
        }

        Log.Debug("Terrain skirt sections={SectionCount}, triangles={TriangleCount}, flat edges skipped={FlatEdgesSkipped}",
            mesh.SkirtSections, mesh.SkirtTriangles, mesh.FlatEdgesSkipped);
    }

    public void UploadMesh(PathMeshData mesh)
    {
        UploadMesh(mesh.Vertices, mesh.Indices);
    }

    public void UploadMesh(PathRailingMeshData mesh)
    {
        UploadMesh(mesh.Vertices, mesh.Indices);
    }

    public void UploadModelMesh(ModelVertex[] vertices, uint[] indices)
    {
        if (!useInstances)
            throw new InvalidOperationException("Model vertices can only be uploaded to an instanced model pipeline.");

        UploadModelMeshBuffers(vertices, indices);
    }

    public void UploadMesh(TrackMeshData mesh)
    {
        UploadMesh(mesh.Vertices, mesh.Indices);
    }

    public void UploadMesh(RideSupportMeshData mesh)
    {
        UploadMesh(mesh.Vertices, mesh.Indices);
    }

    public void UploadMesh(RideEntranceExitMeshData mesh)
    {
        UploadMesh(mesh.Vertices, mesh.Indices);
    }

    public void UploadInstances<T>(ReadOnlySpan<T> instances, uint currentFrame = 0) where T : unmanaged
    {
        if (!useInstances)
            throw new InvalidOperationException("Instance data can only be uploaded to an instanced model pipeline.");

        _currentInstanceBuffer = checked((int)currentFrame);
        var buffer = _instanceBuffers[_currentInstanceBuffer];

        if (instances.Length == 0)
            return;

        var device = context.LogicalDevice;
        var instanceBytes = MemoryMarshal.AsBytes(instances);
        var size = checked((ulong)instanceBytes.Length);
        if (size > buffer.Capacity) {
            var capacity = Math.Max(size, buffer.Capacity * 2);
            ClearInstanceBuffer();
            AllocateBuffer(capacity, BufferUsageFlags.VertexBufferBit,
                MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit,
                out buffer.Buffer, out buffer.Memory);
            buffer.Capacity = capacity;
        }

        try {
            void* instanceData;
            if (context.Api.MapMemory(device, buffer.Memory, 0, size, 0, &instanceData) != Result.Success)
                throw new InvalidOperationException("Failed to map model instance buffer memory.");

            instanceBytes.CopyTo(new Span<byte>(instanceData, instanceBytes.Length));
            context.Api.UnmapMemory(device, buffer.Memory);
        }
        catch {
            ClearInstanceBuffer();
            throw;
        }
    }

    private void UploadMesh(TerrainVertex[] vertices, uint[] indices)
    {
        if (vertices.Length == 0 || indices.Length == 0) {
            ClearMesh();
            return;
        }

        var vk = context.Api;
        var device = context.LogicalDevice;
        var vertexBufferSize = checked((ulong)Marshal.SizeOf<TerrainVertex>() * (ulong)vertices.Length);
        AllocateBuffer(vertexBufferSize, BufferUsageFlags.VertexBufferBit,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit, out _vertexBuffer, out _vertexBufferMemory);

        void* vertexData;
        vk.MapMemory(device, _vertexBufferMemory, 0, vertexBufferSize, 0, &vertexData);
        var vertexSpan = new Span<TerrainVertex>(vertexData, vertices.Length);
        vertices.AsSpan().CopyTo(vertexSpan);
        vk.UnmapMemory(device, _vertexBufferMemory);

        var indexBufferSize = checked(sizeof(uint) * (ulong)indices.Length);
        AllocateBuffer(indexBufferSize, BufferUsageFlags.IndexBufferBit,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit, out _indexBuffer, out _indexBufferMemory);

        void* indexData;
        vk.MapMemory(device, _indexBufferMemory, 0, indexBufferSize, 0, &indexData);
        var indexSpan = new Span<uint>(indexData, indices.Length);
        indices.AsSpan().CopyTo(indexSpan);
        vk.UnmapMemory(device, _indexBufferMemory);
        IndexCount = checked((uint)indices.Length);
    }

    private void UploadMesh(PathStructureVertex[] vertices, uint[] indices)
    {
        if (vertices.Length == 0 || indices.Length == 0) {
            ClearMesh();
            return;
        }

        var vk = context.Api;
        var device = context.LogicalDevice;
        var vertexBufferSize = checked((ulong)Marshal.SizeOf<PathStructureVertex>() * (ulong)vertices.Length);
        AllocateBuffer(vertexBufferSize, BufferUsageFlags.VertexBufferBit,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit, out _vertexBuffer, out _vertexBufferMemory);

        void* vertexData;
        vk.MapMemory(device, _vertexBufferMemory, 0, vertexBufferSize, 0, &vertexData);
        var vertexSpan = new Span<PathStructureVertex>(vertexData, vertices.Length);
        vertices.AsSpan().CopyTo(vertexSpan);
        vk.UnmapMemory(device, _vertexBufferMemory);

        var indexBufferSize = checked(sizeof(uint) * (ulong)indices.Length);
        AllocateBuffer(indexBufferSize, BufferUsageFlags.IndexBufferBit,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit, out _indexBuffer, out _indexBufferMemory);

        void* indexData;
        vk.MapMemory(device, _indexBufferMemory, 0, indexBufferSize, 0, &indexData);
        var indexSpan = new Span<uint>(indexData, indices.Length);
        indices.AsSpan().CopyTo(indexSpan);
        vk.UnmapMemory(device, _indexBufferMemory);
        IndexCount = checked((uint)indices.Length);
    }

    private void UploadModelMeshBuffers(ModelVertex[] vertices, uint[] indices)
    {
        if (vertices.Length == 0 || indices.Length == 0) {
            ClearMesh();
            return;
        }

        var vk = context.Api;
        var device = context.LogicalDevice;
        var vertexBufferSize = checked((ulong)Marshal.SizeOf<ModelVertex>() * (ulong)vertices.Length);
        AllocateBuffer(vertexBufferSize, BufferUsageFlags.VertexBufferBit,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit, out _vertexBuffer, out _vertexBufferMemory);

        void* vertexData;
        vk.MapMemory(device, _vertexBufferMemory, 0, vertexBufferSize, 0, &vertexData);
        vertices.AsSpan().CopyTo(new Span<ModelVertex>(vertexData, vertices.Length));
        vk.UnmapMemory(device, _vertexBufferMemory);

        var indexBufferSize = checked(sizeof(uint) * (ulong)indices.Length);
        AllocateBuffer(indexBufferSize, BufferUsageFlags.IndexBufferBit,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit, out _indexBuffer, out _indexBufferMemory);

        void* indexData;
        vk.MapMemory(device, _indexBufferMemory, 0, indexBufferSize, 0, &indexData);
        indices.AsSpan().CopyTo(new Span<uint>(indexData, indices.Length));
        vk.UnmapMemory(device, _indexBufferMemory);
        IndexCount = checked((uint)indices.Length);
    }

    private void UploadMesh(TrackVertex[] vertices, uint[] indices)
    {
        if (vertices.Length == 0 || indices.Length == 0) {
            ClearMesh();
            return;
        }

        var vk = context.Api;
        var device = context.LogicalDevice;
        var vertexBufferSize = checked((ulong)Marshal.SizeOf<TrackVertex>() * (ulong)vertices.Length);
        AllocateBuffer(vertexBufferSize, BufferUsageFlags.VertexBufferBit,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit, out _vertexBuffer, out _vertexBufferMemory);

        void* vertexData;
        vk.MapMemory(device, _vertexBufferMemory, 0, vertexBufferSize, 0, &vertexData);
        var vertexSpan = new Span<TrackVertex>(vertexData, vertices.Length);
        vertices.AsSpan().CopyTo(vertexSpan);
        vk.UnmapMemory(device, _vertexBufferMemory);

        var indexBufferSize = checked(sizeof(uint) * (ulong)indices.Length);
        AllocateBuffer(indexBufferSize, BufferUsageFlags.IndexBufferBit,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit, out _indexBuffer, out _indexBufferMemory);

        void* indexData;
        vk.MapMemory(device, _indexBufferMemory, 0, indexBufferSize, 0, &indexData);
        var indexSpan = new Span<uint>(indexData, indices.Length);
        indices.AsSpan().CopyTo(indexSpan);
        vk.UnmapMemory(device, _indexBufferMemory);
        IndexCount = checked((uint)indices.Length);
    }

    public void ClearMesh()
    {
        var vk = context.Api;
        var device = context.LogicalDevice;

        if (_vertexBuffer.Handle != 0)
            vk.DestroyBuffer(device, _vertexBuffer, null);

        if (_vertexBufferMemory.Handle != 0)
            vk.FreeMemory(device, _vertexBufferMemory, null);

        if (_indexBuffer.Handle != 0)
            vk.DestroyBuffer(device, _indexBuffer, null);

        if (_indexBufferMemory.Handle != 0)
            vk.FreeMemory(device, _indexBufferMemory, null);

        _vertexBuffer = default;
        _vertexBufferMemory = default;
        _indexBuffer = default;
        _indexBufferMemory = default;
        IndexCount = 0;
        for (var i = 0; i < _instanceBuffers.Length; i++) {
            _currentInstanceBuffer = i;
            ClearInstanceBuffer();
        }
        _currentInstanceBuffer = 0;
    }

    private void ClearInstanceBuffer()
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        var buffer = _instanceBuffers[_currentInstanceBuffer];

        if (buffer.Buffer.Handle != 0)
            vk.DestroyBuffer(device, buffer.Buffer, null);

        if (buffer.Memory.Handle != 0)
            vk.FreeMemory(device, buffer.Memory, null);

        buffer.Buffer = default;
        buffer.Memory = default;
        buffer.Capacity = 0;
    }

    private sealed class InstanceBufferResources
    {
        public Buffer Buffer;
        public DeviceMemory Memory;
        public ulong Capacity;
    }

    private void UploadTextureArray(Image image, Buffer stagingBuffer, BufferImageCopy[] regions, uint mipLevels)
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        var allocationInfo = new CommandBufferAllocateInfo {
            SType = StructureType.CommandBufferAllocateInfo,
            CommandPool = _commandPool,
            Level = CommandBufferLevel.Primary,
            CommandBufferCount = 1,
        };

        if (vk.AllocateCommandBuffers(device, in allocationInfo, out var commandBuffer) != Result.Success)
            throw new Exception("Failed to allocate a one-time command buffer.");

        try {
            var beginInfo = new CommandBufferBeginInfo {
                SType = StructureType.CommandBufferBeginInfo,
                Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
            };

            vk.BeginCommandBuffer(commandBuffer, in beginInfo);

            var toTransfer = new ImageMemoryBarrier {
                SType = StructureType.ImageMemoryBarrier,
                OldLayout = ImageLayout.Undefined,
                NewLayout = ImageLayout.TransferDstOptimal,
                SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
                DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
                Image = image,
                SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, mipLevels, 0, (uint)materials.LayerCount),
                SrcAccessMask = AccessFlags.None,
                DstAccessMask = AccessFlags.TransferWriteBit,
            };

            vk.CmdPipelineBarrier(commandBuffer, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, &toTransfer);

            fixed (BufferImageCopy* regionsPointer = regions)
                vk.CmdCopyBufferToImage(commandBuffer, stagingBuffer, image,
                    ImageLayout.TransferDstOptimal, (uint)regions.Length, regionsPointer);

            for (uint mipLevel = 1; mipLevel < mipLevels; mipLevel++) {
                var sourceMipLevel = mipLevel - 1;
                var sourceWidth = Math.Max(1u, (uint)materials.Width >> (int)sourceMipLevel);
                var sourceHeight = Math.Max(1u, (uint)materials.Height >> (int)sourceMipLevel);
                var destinationWidth = Math.Max(1u, (uint)materials.Width >> (int)mipLevel);
                var destinationHeight = Math.Max(1u, (uint)materials.Height >> (int)mipLevel);

                var toBlitSource = new ImageMemoryBarrier {
                    SType = StructureType.ImageMemoryBarrier,
                    OldLayout = ImageLayout.TransferDstOptimal,
                    NewLayout = ImageLayout.TransferSrcOptimal,
                    SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
                    DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
                    Image = image,
                    SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, sourceMipLevel, 1, 0, (uint)materials.LayerCount),
                    SrcAccessMask = AccessFlags.TransferWriteBit,
                    DstAccessMask = AccessFlags.TransferReadBit,
                };

                vk.CmdPipelineBarrier(commandBuffer, PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, &toBlitSource);

                var blit = new ImageBlit {
                    SrcSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, sourceMipLevel, 0, (uint)materials.LayerCount),
                    DstSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, mipLevel, 0, (uint)materials.LayerCount),
                };
                blit.SrcOffsets[0] = new Offset3D(0, 0, 0);
                blit.SrcOffsets[1] = new Offset3D((int)sourceWidth, (int)sourceHeight, 1);
                blit.DstOffsets[0] = new Offset3D(0, 0, 0);
                blit.DstOffsets[1] = new Offset3D((int)destinationWidth, (int)destinationHeight, 1);
                vk.CmdBlitImage(commandBuffer, image, ImageLayout.TransferSrcOptimal,
                    image, ImageLayout.TransferDstOptimal, 1, &blit, Filter.Linear);

                var sourceMipToShader = new ImageMemoryBarrier {
                    SType = StructureType.ImageMemoryBarrier,
                    OldLayout = ImageLayout.TransferSrcOptimal,
                    NewLayout = ImageLayout.ShaderReadOnlyOptimal,
                    SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
                    DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
                    Image = image,
                    SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, sourceMipLevel, 1, 0, (uint)materials.LayerCount),
                    SrcAccessMask = AccessFlags.TransferReadBit,
                    DstAccessMask = AccessFlags.ShaderReadBit,
                };

                vk.CmdPipelineBarrier(commandBuffer, PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit, 0, 0, null, 0, null, 1, &sourceMipToShader);
            }

            var lastMipToShader = new ImageMemoryBarrier {
                SType = StructureType.ImageMemoryBarrier,
                OldLayout = ImageLayout.TransferDstOptimal,
                NewLayout = ImageLayout.ShaderReadOnlyOptimal,
                SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
                DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
                Image = image,
                SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, mipLevels - 1, 1, 0, (uint)materials.LayerCount),
                SrcAccessMask = AccessFlags.TransferWriteBit,
                DstAccessMask = AccessFlags.ShaderReadBit,
            };

            vk.CmdPipelineBarrier(commandBuffer, PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit, 0, 0, null, 0, null, 1, &lastMipToShader);

            vk.EndCommandBuffer(commandBuffer);
            var submitInfo = new SubmitInfo {
                SType = StructureType.SubmitInfo,
                CommandBufferCount = 1,
                PCommandBuffers = &commandBuffer,
            };

            if (vk.QueueSubmit(context.GraphicsQueue, 1, in submitInfo, default) != Result.Success || vk.QueueWaitIdle(context.GraphicsQueue) != Result.Success)
                throw new Exception("Failed to submit terrain texture upload commands.");
        }
        finally {
            vk.FreeCommandBuffers(device, _commandPool, 1, in commandBuffer);
        }
    }

    private void AllocateBuffer(ulong size, BufferUsageFlags usage, MemoryPropertyFlags properties, out Buffer buffer, out DeviceMemory bufferMemory)
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        BufferCreateInfo bufferInfo = new() { SType = StructureType.BufferCreateInfo, Size = size, Usage = usage, SharingMode = SharingMode.Exclusive };

        if (vk.CreateBuffer(device, ref bufferInfo, null, out buffer) != Result.Success)
            throw new Exception("Failed to generate structural buffer layout.");

        vk.GetBufferMemoryRequirements(device, buffer, out MemoryRequirements requirements);
        context.TryFindMemoryType(requirements.MemoryTypeBits, properties, out var memoryTypeIndex);

        MemoryAllocateInfo allocationInfo = new() { SType = StructureType.MemoryAllocateInfo, AllocationSize = requirements.Size, MemoryTypeIndex = memoryTypeIndex };
        vk.AllocateMemory(device, ref allocationInfo, null, out bufferMemory);
        vk.BindBufferMemory(device, buffer, bufferMemory, 0);
    }

    private void DestroyTextureResources()
    {
        if (context.LogicalDevice.Handle == 0) return;

        var vk = context.Api;
        var device = context.LogicalDevice;

        if (_descriptorPool.Handle != 0)
            vk.DestroyDescriptorPool(device, _descriptorPool, null);

        if (_textureSampler.Handle != 0)
            vk.DestroySampler(device, _textureSampler, null);

        if (_textureView.Handle != 0)
            vk.DestroyImageView(device, _textureView, null);

        if (_normalTextureView.Handle != 0)
            vk.DestroyImageView(device, _normalTextureView, null);

        if (_specularTextureView.Handle != 0)
            vk.DestroyImageView(device, _specularTextureView, null);

        if (_textureImage.Handle != 0)
            vk.DestroyImage(device, _textureImage, null);

        if (_normalTextureImage.Handle != 0)
            vk.DestroyImage(device, _normalTextureImage, null);

        if (_specularTextureImage.Handle != 0)
            vk.DestroyImage(device, _specularTextureImage, null);

        if (_textureMemory.Handle != 0)
            vk.FreeMemory(device, _textureMemory, null);

        if (_normalTextureMemory.Handle != 0)
            vk.FreeMemory(device, _normalTextureMemory, null);

        if (_specularTextureMemory.Handle != 0)
            vk.FreeMemory(device, _specularTextureMemory, null);

        _descriptorPool = default;
        DescriptorSet = default;
        _textureSampler = default;
        _textureView = default;
        _normalTextureView = default;
        _specularTextureView = default;
        _textureImage = default;
        _normalTextureImage = default;
        _specularTextureImage = default;
        _textureMemory = default;
        _normalTextureMemory = default;
        _specularTextureMemory = default;
    }

    public void Dispose()
    {
        if (context.LogicalDevice.Handle == 0) return;

        var vk = context.Api;
        var device = context.LogicalDevice;

        ClearMesh();

        if (ownsPipeline && Pipeline.Handle != 0)
            vk.DestroyPipeline(device, Pipeline, null);

        if (ownsPipeline && WireframePipeline.Handle != 0)
            vk.DestroyPipeline(device, WireframePipeline, null);

        if (ownsPipeline)
            foreach (var variant in translucentVariants.Values) {
                if (variant.Fill.Handle != 0) vk.DestroyPipeline(device, variant.Fill, null);
                if (variant.Wireframe.Handle != 0) vk.DestroyPipeline(device, variant.Wireframe, null);
            }

        if (ownsPipeline && PipelineLayout.Handle != 0)
            vk.DestroyPipelineLayout(device, PipelineLayout, null);

        DestroyTextureResources();

        if (ownsPipeline && _descriptorSetLayout.Handle != 0)
            vk.DestroyDescriptorSetLayout(device, _descriptorSetLayout, null);

        Pipeline = default;
        WireframePipeline = default;
        PipelineLayout = default;
        _descriptorSetLayout = default;
    }
}
