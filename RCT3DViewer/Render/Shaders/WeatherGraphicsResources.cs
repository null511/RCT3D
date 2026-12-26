using RCT3D.Render.Buffers;
using RCT3D.Render.StaticLighting;
using ShaderDefinitions.Internal;
using Silk.NET.Vulkan;
using StbImageSharp;
using System.Runtime.InteropServices;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace RCT3D.Render.Shaders;

internal sealed unsafe class WeatherGraphicsResources : IDisposable
{
    public const uint DepthPassIndex = uint.MaxValue;
    public const uint SheetGridSize = 21;
    public const uint SheetCount = SheetGridSize * SheetGridSize;
    private readonly VulkanDeviceContext context;
    private readonly WeatherDepthTargets depthTargets;
    private readonly CommandPool commandPool;
    private readonly List<(Image Image, DeviceMemory Memory, ImageView View)> textures = new(2);
    private DescriptorSetLayout textureLayout;
    private DescriptorSetLayout depthLayout;
    private DescriptorPool descriptorPool;
    private DescriptorSet textureSet;
    private DescriptorSet depthSet;
    private Sampler textureSampler;
    private DescriptorSetLayout rainSceneLayout;
    private DescriptorSetLayout staticLightLayout;
    private PipelineLayout pipelineLayout;
    private Pipeline pipeline;
    private Pipeline snowPipeline;
    private readonly Dictionary<ShaderFeatures, Pipeline> rainVariants = new();
    private readonly Dictionary<ShaderFeatures, Pipeline> snowVariants = new();
    private bool disposed;

    public DescriptorSet DepthDescriptorSet => depthSet;

    public WeatherGraphicsResources(VulkanDeviceContext context, CommandPool commandPool, RenderPass renderPass,
        DescriptorSetLayout uniformLayout, WeatherDepthTargets depthTargets)
    {
        this.context = context;
        this.commandPool = commandPool;
        this.depthTargets = depthTargets;
        try {
            CreateTextures();
            CreateDescriptors();
            CreatePipeline(renderPass, uniformLayout);
        }
        catch {
            Dispose();
            throw;
        }
    }

    private void CreateTextures()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Assets", "Weather");
        textures.Add(LoadTexture(Path.Combine(directory, "rain.png")));
        textures.Add(LoadTexture(Path.Combine(directory, "snow.png")));

        var info = new SamplerCreateInfo {
            SType = StructureType.SamplerCreateInfo,
            MagFilter = Filter.Linear,
            MinFilter = Filter.Linear,
            MipmapMode = SamplerMipmapMode.Linear,
            AddressModeU = SamplerAddressMode.Repeat,
            AddressModeV = SamplerAddressMode.Repeat,
            AddressModeW = SamplerAddressMode.Repeat,
            MaxAnisotropy = 1.0f,
            MinLod = 0.0f,
            MaxLod = 16.0f,
        };
        Check(context.Api.CreateSampler(context.LogicalDevice, in info, null, out textureSampler), "weather texture sampler");
    }

    private (Image Image, DeviceMemory Memory, ImageView View) LoadTexture(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Required weather mask asset is missing: {path}", path);

        ImageResult decoded;
        try {
            using var stream = File.OpenRead(path);
            decoded = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            if (decoded.Width <= 0 || decoded.Height <= 0 || decoded.Data.Length != checked(decoded.Width * decoded.Height * 4))
                throw new InvalidDataException("The decoded image has invalid dimensions or pixel data.");
        }
        catch (Exception exception) when (exception is not FileNotFoundException) {
            throw new InvalidDataException($"Weather mask asset '{path}' is invalid.", exception);
        }

        var vk = context.Api;
        var device = context.LogicalDevice;
        vk.GetPhysicalDeviceFormatProperties(context.PhysicalDevice, Format.R8G8B8A8Unorm, out var properties);
        var requiredFeatures = FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.BlitSrcBit
            | FormatFeatureFlags.BlitDstBit | FormatFeatureFlags.SampledImageFilterLinearBit;
        if ((properties.OptimalTilingFeatures & requiredFeatures) != requiredFeatures)
            throw new NotSupportedException("Weather mask format does not support filtered mipmap generation.");

        var mipLevels = 1u + (uint)Math.Floor(Math.Log2(Math.Max(decoded.Width, decoded.Height)));
        Buffer staging = default;
        DeviceMemory stagingMemory = default;
        Image imageHandle = default;
        DeviceMemory imageMemory = default;
        ImageView view = default;
        try {
            var byteCount = checked((ulong)decoded.Data.Length);
            var bufferInfo = new BufferCreateInfo {
                SType = StructureType.BufferCreateInfo,
                Size = byteCount,
                Usage = BufferUsageFlags.TransferSrcBit,
                SharingMode = SharingMode.Exclusive,
            };
            Check(vk.CreateBuffer(device, in bufferInfo, null, out staging), "weather texture staging buffer");
            vk.GetBufferMemoryRequirements(device, staging, out var bufferRequirements);
            var hostAllocation = new MemoryAllocateInfo {
                SType = StructureType.MemoryAllocateInfo,
                AllocationSize = bufferRequirements.Size,
                MemoryTypeIndex = context.FindMemoryType(bufferRequirements.MemoryTypeBits,
                    MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit),
            };
            Check(vk.AllocateMemory(device, in hostAllocation, null, out stagingMemory), "weather texture staging memory");
            Check(vk.BindBufferMemory(device, staging, stagingMemory, 0), "weather texture staging buffer binding");
            void* mapped;
            Check(vk.MapMemory(device, stagingMemory, 0, byteCount, 0, &mapped), "map weather texture staging memory");
            Marshal.Copy(decoded.Data, 0, (IntPtr)mapped, decoded.Data.Length);
            vk.UnmapMemory(device, stagingMemory);

            var imageInfo = new ImageCreateInfo {
                SType = StructureType.ImageCreateInfo,
                ImageType = ImageType.Type2D,
                Format = Format.R8G8B8A8Unorm,
                Extent = new Extent3D((uint)decoded.Width, (uint)decoded.Height, 1),
                MipLevels = mipLevels,
                ArrayLayers = 1,
                Samples = SampleCountFlags.Count1Bit,
                Tiling = ImageTiling.Optimal,
                Usage = ImageUsageFlags.TransferSrcBit | ImageUsageFlags.TransferDstBit | ImageUsageFlags.SampledBit,
                SharingMode = SharingMode.Exclusive,
                InitialLayout = ImageLayout.Undefined,
            };
            Check(vk.CreateImage(device, in imageInfo, null, out imageHandle), "weather mask image");
            vk.GetImageMemoryRequirements(device, imageHandle, out var imageRequirements);
            var deviceAllocation = new MemoryAllocateInfo {
                SType = StructureType.MemoryAllocateInfo,
                AllocationSize = imageRequirements.Size,
                MemoryTypeIndex = context.FindMemoryType(imageRequirements.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit),
            };
            Check(vk.AllocateMemory(device, in deviceAllocation, null, out imageMemory), "weather mask image memory");
            Check(vk.BindImageMemory(device, imageHandle, imageMemory, 0), "weather mask image binding");
            UploadTexture(imageHandle, staging, decoded.Width, decoded.Height, mipLevels);

            var viewInfo = new ImageViewCreateInfo {
                SType = StructureType.ImageViewCreateInfo,
                Image = imageHandle,
                ViewType = ImageViewType.Type2D,
                Format = Format.R8G8B8A8Unorm,
                SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, mipLevels, 0, 1),
            };
            Check(vk.CreateImageView(device, in viewInfo, null, out view), "weather mask image view");
            return (imageHandle, imageMemory, view);
        }
        catch {
            if (view.Handle != 0) vk.DestroyImageView(device, view, null);
            if (imageHandle.Handle != 0) vk.DestroyImage(device, imageHandle, null);
            if (imageMemory.Handle != 0) vk.FreeMemory(device, imageMemory, null);
            throw;
        }
        finally {
            if (staging.Handle != 0) vk.DestroyBuffer(device, staging, null);
            if (stagingMemory.Handle != 0) vk.FreeMemory(device, stagingMemory, null);
        }
    }

    private void UploadTexture(Image image, Buffer staging, int width, int height, uint mipLevels)
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        var allocation = new CommandBufferAllocateInfo {
            SType = StructureType.CommandBufferAllocateInfo,
            CommandPool = commandPool,
            Level = CommandBufferLevel.Primary,
            CommandBufferCount = 1,
        };
        Check(vk.AllocateCommandBuffers(device, in allocation, out var command), "weather texture upload command buffer");
        try {
            var begin = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit };
            Check(vk.BeginCommandBuffer(command, in begin), "begin weather texture upload");
            var toTransfer = new ImageMemoryBarrier {
                SType = StructureType.ImageMemoryBarrier,
                OldLayout = ImageLayout.Undefined,
                NewLayout = ImageLayout.TransferDstOptimal,
                SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
                DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
                Image = image,
                SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, mipLevels, 0, 1),
                DstAccessMask = AccessFlags.TransferWriteBit,
            };
            vk.CmdPipelineBarrier(command, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, &toTransfer);
            var copy = new BufferImageCopy {
                ImageSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1),
                ImageExtent = new Extent3D((uint)width, (uint)height, 1),
            };
            vk.CmdCopyBufferToImage(command, staging, image, ImageLayout.TransferDstOptimal, 1, &copy);
            for (uint level = 1; level < mipLevels; level++) {
                var previous = level - 1;
                var sourceWidth = Math.Max(1, width >> (int)previous);
                var sourceHeight = Math.Max(1, height >> (int)previous);
                var destinationWidth = Math.Max(1, width >> (int)level);
                var destinationHeight = Math.Max(1, height >> (int)level);
                var sourceBarrier = new ImageMemoryBarrier {
                    SType = StructureType.ImageMemoryBarrier,
                    OldLayout = ImageLayout.TransferDstOptimal,
                    NewLayout = ImageLayout.TransferSrcOptimal,
                    SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
                    DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
                    Image = image,
                    SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, previous, 1, 0, 1),
                    SrcAccessMask = AccessFlags.TransferWriteBit,
                    DstAccessMask = AccessFlags.TransferReadBit,
                };
                vk.CmdPipelineBarrier(command, PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, &sourceBarrier);
                var blit = new ImageBlit {
                    SrcSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, previous, 0, 1),
                    DstSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, level, 0, 1),
                };
                blit.SrcOffsets[1] = new Offset3D(sourceWidth, sourceHeight, 1);
                blit.DstOffsets[1] = new Offset3D(destinationWidth, destinationHeight, 1);
                vk.CmdBlitImage(command, image, ImageLayout.TransferSrcOptimal, image, ImageLayout.TransferDstOptimal, 1, &blit, Filter.Linear);
                var sourceReady = new ImageMemoryBarrier {
                    SType = StructureType.ImageMemoryBarrier,
                    OldLayout = ImageLayout.TransferSrcOptimal,
                    NewLayout = ImageLayout.ShaderReadOnlyOptimal,
                    SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
                    DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
                    Image = image,
                    SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, previous, 1, 0, 1),
                    SrcAccessMask = AccessFlags.TransferReadBit,
                    DstAccessMask = AccessFlags.ShaderReadBit,
                };
                vk.CmdPipelineBarrier(command, PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit, 0, 0, null, 0, null, 1, &sourceReady);
            }
            var finalReady = new ImageMemoryBarrier {
                SType = StructureType.ImageMemoryBarrier,
                OldLayout = ImageLayout.TransferDstOptimal,
                NewLayout = ImageLayout.ShaderReadOnlyOptimal,
                SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
                DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
                Image = image,
                SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, mipLevels - 1, 1, 0, 1),
                SrcAccessMask = AccessFlags.TransferWriteBit,
                DstAccessMask = AccessFlags.ShaderReadBit,
            };
            vk.CmdPipelineBarrier(command, PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit, 0, 0, null, 0, null, 1, &finalReady);
            Check(vk.EndCommandBuffer(command), "end weather texture upload");
            var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &command };
            Check(vk.QueueSubmit(context.GraphicsQueue, 1, in submit, default), "submit weather texture upload");
            Check(vk.QueueWaitIdle(context.GraphicsQueue), "wait for weather texture upload");
        }
        finally {
            vk.FreeCommandBuffers(device, allocation.CommandPool, 1, &command);
        }
    }

    public static DescriptorSetLayout CreateDepthDescriptorLayout(VulkanDeviceContext context)
    {
        var bindings = stackalloc DescriptorSetLayoutBinding[3] {
            new() { Binding = 0, DescriptorType = DescriptorType.SampledImage, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit | ShaderStageFlags.ComputeBit },
            new() { Binding = 1, DescriptorType = DescriptorType.Sampler, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit | ShaderStageFlags.ComputeBit },
            new() { Binding = 2, DescriptorType = DescriptorType.Sampler, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit | ShaderStageFlags.ComputeBit },
        };
        var info = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 3, PBindings = bindings };
        Check(context.Api.CreateDescriptorSetLayout(context.LogicalDevice, in info, null, out var layout), "weather depth descriptor layout");
        return layout;
    }

    private void CreateDescriptors()
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        var textureBindings = new[] {
            new DescriptorSetLayoutBinding { Binding = 0, DescriptorType = DescriptorType.SampledImage, DescriptorCount = 2, StageFlags = ShaderStageFlags.FragmentBit },
            new DescriptorSetLayoutBinding { Binding = 1, DescriptorType = DescriptorType.Sampler, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit },
        };
        fixed (DescriptorSetLayoutBinding* bindings = textureBindings) {
            var info = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 2, PBindings = bindings };
            Check(vk.CreateDescriptorSetLayout(device, in info, null, out textureLayout), "weather texture descriptor layout");
        }
        depthLayout = CreateDepthDescriptorLayout(context);
        var sizes = new[] {
            new DescriptorPoolSize { Type = DescriptorType.SampledImage, DescriptorCount = 3 },
            new DescriptorPoolSize { Type = DescriptorType.Sampler, DescriptorCount = 3 },
        };
        fixed (DescriptorPoolSize* poolSizes = sizes) {
            var poolInfo = new DescriptorPoolCreateInfo {
                SType = StructureType.DescriptorPoolCreateInfo,
                MaxSets = 2,
                PoolSizeCount = (uint)sizes.Length,
                PPoolSizes = poolSizes,
            };
            Check(vk.CreateDescriptorPool(device, in poolInfo, null, out descriptorPool), "weather descriptor pool");
        }
        var layouts = stackalloc DescriptorSetLayout[2] { textureLayout, depthLayout };
        var sets = stackalloc DescriptorSet[2];
        var allocate = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = descriptorPool, DescriptorSetCount = 2, PSetLayouts = layouts };
        Check(vk.AllocateDescriptorSets(device, in allocate, sets), "weather descriptor sets");
        textureSet = sets[0];
        depthSet = sets[1];
        var textureViews = stackalloc DescriptorImageInfo[2];
        textureViews[0] = new DescriptorImageInfo { ImageView = textures[0].View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
        textureViews[1] = new DescriptorImageInfo { ImageView = textures[1].View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
        var textureSamplerInfo = new DescriptorImageInfo { Sampler = textureSampler };
        var depthViewInfo = new DescriptorImageInfo { ImageView = depthTargets.View, ImageLayout = ImageLayout.DepthStencilReadOnlyOptimal };
        var depthSamplerInfo = new DescriptorImageInfo { Sampler = depthTargets.Sampler };
        var depthComparisonSamplerInfo = new DescriptorImageInfo { Sampler = depthTargets.ComparisonSampler };
        var writes = stackalloc WriteDescriptorSet[5];
        writes[0] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = textureSet, DstBinding = 0, DescriptorCount = 2, DescriptorType = DescriptorType.SampledImage, PImageInfo = textureViews };
        writes[1] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = textureSet, DstBinding = 1, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &textureSamplerInfo };
        writes[2] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = depthSet, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &depthViewInfo };
        writes[3] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = depthSet, DstBinding = 1, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &depthSamplerInfo };
        writes[4] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = depthSet, DstBinding = 2, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &depthComparisonSamplerInfo };
        vk.UpdateDescriptorSets(device, 5, writes, 0, null);
    }

    private void CreatePipeline(RenderPass renderPass, DescriptorSetLayout uniformLayout)
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        rainSceneLayout = RainSceneResources.CreateSampleLayout(context);
        staticLightLayout = StaticLightResources.CreateLayout(context);
        var layouts = stackalloc DescriptorSetLayout[5] { uniformLayout, textureLayout, depthLayout, rainSceneLayout, staticLightLayout };
        var layoutInfo = new PipelineLayoutCreateInfo {
            SType = StructureType.PipelineLayoutCreateInfo,
            SetLayoutCount = 5,
            PSetLayouts = layouts,
        };
        Check(vk.CreatePipelineLayout(device, in layoutInfo, null, out pipelineLayout), "weather pipeline layout");
        var vertex = CreateShader("rain.vert.spv");
        var fragment = default(ShaderModule);
        var snowVertex = default(ShaderModule);
        var snowFragment = default(ShaderModule);
        var snowFragmentWithoutPointLights = default(ShaderModule);
        var entry = Marshal.StringToHGlobalAnsi("main");
        try {
            fragment = CreateShader("rain.frag.spv");
            var stages = stackalloc PipelineShaderStageCreateInfo[2];
            stages[0] = new PipelineShaderStageCreateInfo { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.VertexBit, Module = vertex, PName = (byte*)entry };
            stages[1] = new PipelineShaderStageCreateInfo { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.FragmentBit, Module = fragment, PName = (byte*)entry };
            var vertexInput = new PipelineVertexInputStateCreateInfo { SType = StructureType.PipelineVertexInputStateCreateInfo };
            var assembly = new PipelineInputAssemblyStateCreateInfo { SType = StructureType.PipelineInputAssemblyStateCreateInfo, Topology = PrimitiveTopology.TriangleList };
            var viewport = new PipelineViewportStateCreateInfo { SType = StructureType.PipelineViewportStateCreateInfo, ViewportCount = 1, ScissorCount = 1 };
            var raster = new PipelineRasterizationStateCreateInfo { SType = StructureType.PipelineRasterizationStateCreateInfo, PolygonMode = PolygonMode.Fill, CullMode = CullModeFlags.None, FrontFace = FrontFace.CounterClockwise, LineWidth = 1.0f };
            var multisample = new PipelineMultisampleStateCreateInfo { SType = StructureType.PipelineMultisampleStateCreateInfo, RasterizationSamples = SampleCountFlags.Count1Bit };
            var depth = new PipelineDepthStencilStateCreateInfo { SType = StructureType.PipelineDepthStencilStateCreateInfo, DepthTestEnable = true, DepthWriteEnable = true, DepthCompareOp = CompareOp.LessOrEqual, MinDepthBounds = 0.0f, MaxDepthBounds = 1.0f };
            var attachment = new PipelineColorBlendAttachmentState {
                BlendEnable = false,
                SrcColorBlendFactor = BlendFactor.One,
                DstColorBlendFactor = BlendFactor.OneMinusSrcAlpha,
                ColorBlendOp = BlendOp.Add,
                SrcAlphaBlendFactor = BlendFactor.One,
                DstAlphaBlendFactor = BlendFactor.OneMinusSrcAlpha,
                AlphaBlendOp = BlendOp.Add,
                ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit | ColorComponentFlags.BBit | ColorComponentFlags.ABit,
            };
            var blend = new PipelineColorBlendStateCreateInfo { SType = StructureType.PipelineColorBlendStateCreateInfo, AttachmentCount = 1, PAttachments = &attachment };
            var dynamicStates = stackalloc DynamicState[2] { DynamicState.Viewport, DynamicState.Scissor };
            var dynamic = new PipelineDynamicStateCreateInfo { SType = StructureType.PipelineDynamicStateCreateInfo, DynamicStateCount = 2, PDynamicStates = dynamicStates };
            var create = new GraphicsPipelineCreateInfo {
                SType = StructureType.GraphicsPipelineCreateInfo,
                StageCount = 2,
                PStages = stages,
                PVertexInputState = &vertexInput,
                PInputAssemblyState = &assembly,
                PViewportState = &viewport,
                PRasterizationState = &raster,
                PMultisampleState = &multisample,
                PDepthStencilState = &depth,
                PColorBlendState = &blend,
                PDynamicState = &dynamic,
                Layout = pipelineLayout,
                RenderPass = renderPass,
                Subpass = 0,
            };
            Check(vk.CreateGraphicsPipelines(device, default, 1, in create, null, out pipeline), "rain sheet pipeline");
            var rainStage = ShaderCatalog.Get("weather/rain", "frag");
            foreach (var features in rainStage.Variants) {
                if (features == rainStage.Features) continue;
                var variantModule = CreateShader(Path.GetFileName(ShaderFile.GetVariant(rainStage.Name, "frag", features)));
                try {
                    stages[1].Module = variantModule;
                    Check(vk.CreateGraphicsPipelines(device, default, 1, in create, null, out var variant), $"rain pipeline {features}");
                    rainVariants.Add(features, variant);
                }
                finally { vk.DestroyShaderModule(device, variantModule, null); }
            }
            snowVertex = CreateShader("snow.vert.spv");
            snowFragment = CreateShader("snow.frag.spv");
            stages[0].Module = snowVertex;
            stages[1].Module = snowFragment;
            attachment.BlendEnable = true;
            Check(vk.CreateGraphicsPipelines(device, default, 1, in create, null, out snowPipeline), "snow sheet pipeline");
            var snowStage = ShaderCatalog.Get("weather/snow", "frag");
            foreach (var features in snowStage.Variants) {
                if (features == snowStage.Features) continue;
                snowFragmentWithoutPointLights = CreateShader(Path.GetFileName(ShaderFile.GetVariant(snowStage.Name, "frag", features)));
                try {
                    stages[1].Module = snowFragmentWithoutPointLights;
                    Check(vk.CreateGraphicsPipelines(device, default, 1, in create, null, out var variant), $"snow pipeline {features}");
                    snowVariants.Add(features, variant);
                }
                finally {
                    vk.DestroyShaderModule(device, snowFragmentWithoutPointLights, null);
                    snowFragmentWithoutPointLights = default;
                }
            }
        }
        finally {
            Marshal.FreeHGlobal(entry);
            if (snowVertex.Handle != 0) vk.DestroyShaderModule(device, snowVertex, null);
            if (snowFragment.Handle != 0) vk.DestroyShaderModule(device, snowFragment, null);
            if (snowFragmentWithoutPointLights.Handle != 0) vk.DestroyShaderModule(device, snowFragmentWithoutPointLights, null);
            if (fragment.Handle != 0) vk.DestroyShaderModule(device, fragment, null);
            vk.DestroyShaderModule(device, vertex, null);
        }
    }

    private ShaderModule CreateShader(string name)
    {
        var bytes = context.Shaders.Get(Path.Combine(AppContext.BaseDirectory, "Shaders", "weather", name));
        fixed (byte* code = bytes) {
            var info = new ShaderModuleCreateInfo { SType = StructureType.ShaderModuleCreateInfo, CodeSize = (nuint)bytes.Length, PCode = (uint*)code };
            Check(context.Api.CreateShaderModule(context.LogicalDevice, in info, null, out var shader), $"{name} shader module");
            return shader;
        }
    }

    public void Draw(CommandBuffer commandBuffer, DescriptorSet uniforms, Extent2D extent, bool snow, DescriptorSet rainScene, DescriptorSet staticLights, bool pointLights, bool shadows, bool weatherOcclusion)
    {
        var vk = context.Api;
        var features = (shadows ? ShaderFeatures.Shadows : ShaderFeatures.None)
            | (weatherOcclusion ? ShaderFeatures.WeatherOcclusion : ShaderFeatures.None);
        if (snow && pointLights) features |= ShaderFeatures.PointLights;
        var stage = ShaderCatalog.Get(snow ? "weather/snow" : "weather/rain", "frag");
        var selected = features == stage.Features ? (snow ? snowPipeline : pipeline)
            : (snow ? snowVariants[features] : rainVariants[features]);
        vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, selected);
        var sets = stackalloc DescriptorSet[4] { uniforms, textureSet, depthSet, rainScene };
        vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, pipelineLayout, 0, 4, sets, 0, null);
        if (snow && pointLights)
            vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, pipelineLayout, 4, 1, in staticLights, 0, null);
        var viewport = new Viewport { Width = extent.Width, Height = extent.Height, MinDepth = 0.0f, MaxDepth = 1.0f };
        var scissor = new Rect2D { Extent = extent };
        vk.CmdSetViewport(commandBuffer, 0, 1, &viewport);
        vk.CmdSetScissor(commandBuffer, 0, 1, &scissor);
        vk.CmdDraw(commandBuffer, 6, SheetCount, 0, 0);
    }

    private static void Check(Result result, string operation)
    {
        if (result != Result.Success)
            throw new InvalidOperationException($"Failed to create {operation}: {result}.");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        var vk = context.Api;
        var device = context.LogicalDevice;
        if (pipeline.Handle != 0) vk.DestroyPipeline(device, pipeline, null);
        if (snowPipeline.Handle != 0) vk.DestroyPipeline(device, snowPipeline, null);
        foreach (var variant in rainVariants.Values) vk.DestroyPipeline(device, variant, null);
        foreach (var variant in snowVariants.Values) vk.DestroyPipeline(device, variant, null);
        if (pipelineLayout.Handle != 0) vk.DestroyPipelineLayout(device, pipelineLayout, null);
        if (rainSceneLayout.Handle != 0) vk.DestroyDescriptorSetLayout(device, rainSceneLayout, null);
        if (staticLightLayout.Handle != 0) vk.DestroyDescriptorSetLayout(device, staticLightLayout, null);
        if (descriptorPool.Handle != 0) vk.DestroyDescriptorPool(device, descriptorPool, null);
        if (textureLayout.Handle != 0) vk.DestroyDescriptorSetLayout(device, textureLayout, null);
        if (depthLayout.Handle != 0) vk.DestroyDescriptorSetLayout(device, depthLayout, null);
        if (textureSampler.Handle != 0) vk.DestroySampler(device, textureSampler, null);
        foreach (var texture in textures) {
            if (texture.View.Handle != 0) vk.DestroyImageView(device, texture.View, null);
            if (texture.Image.Handle != 0) vk.DestroyImage(device, texture.Image, null);
            if (texture.Memory.Handle != 0) vk.FreeMemory(device, texture.Memory, null);
        }
        textures.Clear();
        pipeline = default;
        pipelineLayout = default;
        descriptorPool = default;
        textureLayout = default;
        depthLayout = default;
        textureSampler = default;
    }
}
