using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace RCT3D.Render.Peep;

/// <summary>
/// Standalone G-buffer and shadow sprite renderer. The caller owns the device, render passes, uniform layout and
/// graphics-family command pool. Use on the graphics queue thread, with external Vulkan synchronization.
/// Before UploadInstances, wait for that slot's frame fence and discard unsubmitted recordings using it.
/// Before replacing the atlas or disposing, discard all unsubmitted recordings using these resources and
/// wait for all submitted draws to complete. Draw requires the corresponding pass, viewport and scissor active.
/// </summary>
internal sealed unsafe class PeepBillboardRenderer : IDisposable
{
    private readonly VulkanDeviceContext context;
    private readonly CommandPool commandPool;
    private readonly FrameBuffer[] frames;

    private DescriptorSetLayout textureLayout;
    private DescriptorPool descriptorPool;
    private DescriptorSet textureSet;
    private PipelineLayout pipelineLayout;
    private Pipeline pipeline;
    private Pipeline shadowPipeline;
    private Texture atlas;
    private Texture accessoryAtlas;
    private Texture palette;
    private int atlasWidth;
    private int atlasHeight;
    private int accessoryWidth;
    private int accessoryHeight;
    private int colourCount;
    private int currentFrame = -1;
    private bool disposed;
    private readonly bool ownsPipeline;
    private readonly RenderPass pipelineRenderPass;
    private readonly RenderPass pipelineShadowRenderPass;
    private readonly DescriptorSetLayout pipelineUniformLayout;


    public PeepBillboardRenderer(VulkanDeviceContext context, RenderPass renderPass, RenderPass shadowRenderPass,
        DescriptorSetLayout uniformDescriptorSetLayout, CommandPool commandPool, uint framesInFlight)
        : this(context, renderPass, shadowRenderPass, uniformDescriptorSetLayout, commandPool, framesInFlight, false) { }

    public PeepBillboardRenderer(VulkanDeviceContext context, RenderPass renderPass, RenderPass shadowRenderPass,
        DescriptorSetLayout uniformDescriptorSetLayout, CommandPool commandPool, uint framesInFlight, bool ownsPipeline)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (framesInFlight == 0 || framesInFlight > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(framesInFlight));

        if (renderPass.Handle == 0 || shadowRenderPass.Handle == 0 || uniformDescriptorSetLayout.Handle == 0 || commandPool.Handle == 0)
            throw new ArgumentException("Render passes, uniform layout and command pool must be valid.");

        this.context = context;
        this.commandPool = commandPool;
        this.ownsPipeline = ownsPipeline;
        pipelineRenderPass = renderPass;
        pipelineShadowRenderPass = shadowRenderPass;
        pipelineUniformLayout = uniformDescriptorSetLayout;
        frames = Enumerable.Range(0, (int)framesInFlight).Select(_ => new FrameBuffer()).ToArray();
        var shared = context.PeepPipeline;
        if (ownsPipeline && shared is not null)
            throw new InvalidOperationException("Shared peep pipeline is already initialized.");
        if (!ownsPipeline && (shared is null || renderPass.Handle != shared.pipelineRenderPass.Handle
            || shadowRenderPass.Handle != shared.pipelineShadowRenderPass.Handle
            || uniformDescriptorSetLayout.Handle != shared.pipelineUniformLayout.Handle))
            throw new InvalidOperationException("No compatible shared peep pipeline is available.");

        try {
            CreateDescriptors();
            if (!ownsPipeline) {
                pipelineLayout = shared!.pipelineLayout;
                pipeline = shared.pipeline;
                shadowPipeline = shared.shadowPipeline;
            }
            else {
                CreatePipelineLayout(uniformDescriptorSetLayout);
                pipeline = CreatePipeline(renderPass, false);
                shadowPipeline = CreatePipeline(shadowRenderPass, true);
            }
        }
        catch {
            Dispose();
            throw;
        }
    }

    public void UploadAtlas(int width, int height, ReadOnlySpan<byte> indices, ReadOnlySpan<byte> coverage,
        int itemWidth, int itemHeight, ReadOnlySpan<byte> itemIndices, ReadOnlySpan<byte> itemCoverage,
        int colourCount, ReadOnlySpan<byte> paletteRgba)
    {
        ThrowIfDisposed();

        context.Api.GetPhysicalDeviceProperties(context.PhysicalDevice, out var properties);
        var limit = properties.Limits.MaxImageDimension2D;
        if (width <= 0 || height <= 0 || (uint)width > limit || (uint)height > limit
            || itemWidth <= 0 || itemHeight <= 0 || (uint)itemWidth > limit || (uint)itemHeight > limit)
            throw new ArgumentOutOfRangeException(nameof(width), "Atlas dimensions exceed Vulkan's 2D image limit.");
        if (colourCount <= 0 || (uint)(colourCount * 2) > limit || limit < 256)
            throw new ArgumentOutOfRangeException(nameof(colourCount));
        if (paletteRgba.Length != checked(colourCount * 2 * 256 * 4))
            throw new ArgumentException("Palette byte count does not match its dimensions.");

        var packed = PackAtlas(width, height, indices, coverage);
        var packedItems = PackAtlas(itemWidth, itemHeight, itemIndices, itemCoverage);
        Texture newAtlas = default;
        Texture newAccessoryAtlas = default;
        Texture newPalette = default;

        try {
            newAtlas = CreateTexture(width, height, Format.R8G8Unorm, packed);
            newAccessoryAtlas = CreateTexture(itemWidth, itemHeight, Format.R8G8Unorm, packedItems);
            newPalette = CreateTexture(256, colourCount * 2, Format.R8G8B8A8Srgb, paletteRgba);
            Check(context.Api.DeviceWaitIdle(context.LogicalDevice), "wait for atlas replacement");
            var images = stackalloc DescriptorImageInfo[3];
            images[0] = new DescriptorImageInfo { ImageView = newAtlas.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
            images[1] = new DescriptorImageInfo { ImageView = newPalette.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
            images[2] = new DescriptorImageInfo { ImageView = newAccessoryAtlas.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
            var writes = stackalloc WriteDescriptorSet[3];
            for (uint i = 0; i < 3; i++) {
                writes[i] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = textureSet,
                    DstBinding = i, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &images[i] };
            }

            context.Api.UpdateDescriptorSets(context.LogicalDevice, 3, writes, 0, null);
            DestroyTexture(ref atlas);
            DestroyTexture(ref accessoryAtlas);
            DestroyTexture(ref palette);
            atlas = newAtlas;
            accessoryAtlas = newAccessoryAtlas;
            palette = newPalette;
            newAtlas = default;
            newAccessoryAtlas = default;
            newPalette = default;
            atlasWidth = width;
            atlasHeight = height;
            accessoryWidth = itemWidth;
            accessoryHeight = itemHeight;
            this.colourCount = colourCount;
            foreach (var frame in frames) frame.Count = 0;
            currentFrame = -1;
        }
        finally {
            DestroyTexture(ref newAtlas);
            DestroyTexture(ref newAccessoryAtlas);
            DestroyTexture(ref newPalette);
        }
    }

    private static byte[] PackAtlas(int width, int height, ReadOnlySpan<byte> indices, ReadOnlySpan<byte> coverage)
    {
        var pixels = checked(width * height);
        if (indices.Length != pixels || coverage.Length != pixels)
            throw new ArgumentException("Atlas byte count does not match its dimensions.");
        var packed = new byte[checked(pixels * 2)];
        for (var i = 0; i < pixels; i++) {
            packed[i * 2] = indices[i];
            packed[i * 2 + 1] = coverage[i];
        }
        return packed;
    }

    /// <summary>Uploads the instances for a frame slot whose previous GPU use has completed.</summary>
    public void UploadInstances(uint frame, ReadOnlySpan<PeepBillboardInstance> instances)
    {
        ThrowIfDisposed();

        if (frame >= frames.Length) throw new ArgumentOutOfRangeException(nameof(frame));
        if (atlas.View.Handle == 0) throw new InvalidOperationException("Upload an atlas before instances.");

        foreach (var instance in instances) Validate(instance);
        var target = frames[frame];
        var size = checked((ulong)instances.Length * (ulong)sizeof(PeepBillboardInstance));
        target.Count = 0;

        if (size > target.Capacity) {
            var capacity = Math.Max(size, checked(target.Capacity * 2));
            var replacement = CreateBuffer(capacity, BufferUsageFlags.VertexBufferBit);
            DestroyBuffer(ref target.Buffer, ref target.Memory);
            target.Buffer = replacement.Buffer;
            target.Memory = replacement.Memory;
            target.Capacity = capacity;
        }

        if (size != 0) {
            void* mapped;
            Check(context.Api.MapMemory(context.LogicalDevice, target.Memory, 0, size, 0, &mapped), "map instance buffer");
            
            try {
                instances.CopyTo(new Span<PeepBillboardInstance>(mapped, instances.Length));
            }
            finally {
                context.Api.UnmapMemory(context.LogicalDevice, target.Memory);
            }
        }

        target.Count = checked((uint)instances.Length);
        currentFrame = (int)frame;
    }

    /// <summary>Draws a range from the most recently uploaded frame slot.</summary>
    public void Draw(CommandBuffer commandBuffer, DescriptorSet uniformDescriptorSet, uint firstInstance, uint count, int cascade = -1)
    {
        ThrowIfDisposed();

        if (currentFrame < 0) throw new InvalidOperationException("Upload instances before drawing.");

        if (commandBuffer.Handle == 0 || uniformDescriptorSet.Handle == 0) throw new ArgumentException("Invalid command buffer or uniform descriptor set.");
        
        var frame = frames[currentFrame];
        if (firstInstance > frame.Count || count > frame.Count - firstInstance) throw new ArgumentOutOfRangeException(nameof(count));
        if (count == 0) return;

        var vk = context.Api;
        vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, cascade < 0 ? pipeline : shadowPipeline);
        var sets = stackalloc DescriptorSet[2] { uniformDescriptorSet, textureSet };
        vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, pipelineLayout, 0, 2, sets, 0, null);
        if (cascade >= 0) {
            var cascadeIndex = checked((uint)cascade);
            vk.CmdPushConstants(commandBuffer, pipelineLayout, ShaderStageFlags.VertexBit, 0, sizeof(uint), &cascadeIndex);
        }
        var buffer = frame.Buffer;
        ulong offset = 0;
        vk.CmdBindVertexBuffers(commandBuffer, 0, 1, &buffer, &offset);
        vk.CmdDraw(commandBuffer, 6, count, 0, firstInstance);
    }

    private void Validate(PeepBillboardInstance instance)
    {
        static bool Finite(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);
        static bool ValidRect(Vector4 r, int width, int height, bool optional) =>
            float.IsFinite(r.X) && float.IsFinite(r.Y) && float.IsFinite(r.Z) && float.IsFinite(r.W)
            && r.X == MathF.Floor(r.X) && r.Y == MathF.Floor(r.Y) && r.Z == MathF.Floor(r.Z) && r.W == MathF.Floor(r.W)
            && r.X >= 0 && r.Y >= 0 && r.Z >= (optional ? 0 : 1) && r.W >= (optional ? 0 : 1)
            && r.X + r.Z <= width && r.Y + r.W <= height;
        var p = instance.Position;
        var primary = instance.Colours & 255;
        var secondary = (instance.Colours >> 8) & 255;
        var accessory = (instance.Colours >> 16) & 255;
        if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)
            || !ValidRect(instance.BodyRect, atlasWidth, atlasHeight, false)
            || !ValidRect(instance.AccessoryRect, accessoryWidth, accessoryHeight, true)
            || !Finite(instance.Size) || instance.Size.X <= 0 || instance.Size.Y <= 0 || !Finite(instance.Anchor)
            || !Finite(instance.PixelSize) || !Finite(instance.BodyOffset) || !Finite(instance.AccessoryOffset)
            || primary >= colourCount || (secondary != 255 && secondary >= colourCount)
            || (instance.AccessoryRect.Z > 0 && accessory >= colourCount))
            throw new ArgumentException("Invalid peep instance geometry, atlas rectangle or colour.");
    }

    private void CreateDescriptors()
    {
        var vk = context.Api;
        var device = context.LogicalDevice;

        var bindings = stackalloc DescriptorSetLayoutBinding[3];
        for (uint i = 0; i < 3; i++) {
            bindings[i] = new DescriptorSetLayoutBinding {
                Binding = i,
                DescriptorType = DescriptorType.SampledImage,
                DescriptorCount = 1,
                StageFlags = ShaderStageFlags.FragmentBit,
            };
        }

        var layoutInfo = new DescriptorSetLayoutCreateInfo {
            SType = StructureType.DescriptorSetLayoutCreateInfo,
            BindingCount = 3,
            PBindings = bindings,
        };

        if (!ownsPipeline) {
            textureLayout = context.PeepPipeline!.textureLayout;
        }
        else {
            Check(vk.CreateDescriptorSetLayout(device, in layoutInfo, null, out textureLayout), "create texture layout");
        }

        var poolSize = new DescriptorPoolSize {
            Type = DescriptorType.SampledImage,
            DescriptorCount = 3,
        };
        
        var poolInfo = new DescriptorPoolCreateInfo {
            SType = StructureType.DescriptorPoolCreateInfo,
            MaxSets = 1,
            PoolSizeCount = 1,
            PPoolSizes = &poolSize,
        };
        
        Check(vk.CreateDescriptorPool(device, in poolInfo, null, out descriptorPool), "create descriptor pool");
        
        var layout = textureLayout;
        var allocate = new DescriptorSetAllocateInfo {
            SType = StructureType.DescriptorSetAllocateInfo,
            DescriptorPool = descriptorPool,
            DescriptorSetCount = 1,
            PSetLayouts = &layout,
        };

        Check(vk.AllocateDescriptorSets(device, in allocate, out textureSet), "allocate texture descriptor set");
    }

    private void CreatePipelineLayout(DescriptorSetLayout uniforms)
    {
        var layouts = stackalloc DescriptorSetLayout[2] { uniforms, textureLayout };
        var push = new PushConstantRange { StageFlags = ShaderStageFlags.VertexBit, Size = sizeof(uint) };
        var layoutInfo = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 2,
            PSetLayouts = layouts, PushConstantRangeCount = 1, PPushConstantRanges = &push };
        Check(context.Api.CreatePipelineLayout(context.LogicalDevice, in layoutInfo, null, out pipelineLayout), "create pipeline layout");
    }

    private Pipeline CreatePipeline(RenderPass renderPass, bool shadow)
    {
        var vk = context.Api;
        var device = context.LogicalDevice;

        ShaderModule vert = default, frag = default;
        var main = Marshal.StringToHGlobalAnsi("main");

        try {
            vert = LoadShader("vert", shadow);
            frag = LoadShader("frag", shadow);

            var stages = stackalloc PipelineShaderStageCreateInfo[2];
            stages[0] = new PipelineShaderStageCreateInfo { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.VertexBit, Module = vert, PName = (byte*)main };
            stages[1] = new PipelineShaderStageCreateInfo { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.FragmentBit, Module = frag, PName = (byte*)main };
            var binding = new VertexInputBindingDescription { Binding = 0, Stride = (uint)sizeof(PeepBillboardInstance), InputRate = VertexInputRate.Instance };
            var attributes = stackalloc VertexInputAttributeDescription[9];
            attributes[0] = Attribute(0, Format.R32G32B32Sfloat, nameof(PeepBillboardInstance.Position));
            attributes[1] = Attribute(1, Format.R32G32B32A32Sfloat, nameof(PeepBillboardInstance.BodyRect));
            attributes[2] = Attribute(2, Format.R32G32B32A32Sfloat, nameof(PeepBillboardInstance.AccessoryRect));
            attributes[3] = Attribute(3, Format.R32G32Sfloat, nameof(PeepBillboardInstance.Size));
            attributes[4] = Attribute(4, Format.R32G32Sfloat, nameof(PeepBillboardInstance.Anchor));
            attributes[5] = Attribute(5, Format.R32G32Sfloat, nameof(PeepBillboardInstance.PixelSize));
            attributes[6] = Attribute(6, Format.R32G32Sfloat, nameof(PeepBillboardInstance.BodyOffset));
            attributes[7] = Attribute(7, Format.R32G32Sfloat, nameof(PeepBillboardInstance.AccessoryOffset));
            attributes[8] = Attribute(8, Format.R32Uint, nameof(PeepBillboardInstance.Colours));
            var vertex = new PipelineVertexInputStateCreateInfo { SType = StructureType.PipelineVertexInputStateCreateInfo,
                VertexBindingDescriptionCount = 1, PVertexBindingDescriptions = &binding, VertexAttributeDescriptionCount = 9, PVertexAttributeDescriptions = attributes };
            var assembly = new PipelineInputAssemblyStateCreateInfo { SType = StructureType.PipelineInputAssemblyStateCreateInfo, Topology = PrimitiveTopology.TriangleList };
            var viewport = new PipelineViewportStateCreateInfo { SType = StructureType.PipelineViewportStateCreateInfo, ViewportCount = 1, ScissorCount = 1 };
            var dynamics = stackalloc DynamicState[2] { DynamicState.Viewport, DynamicState.Scissor };
            var dynamicState = new PipelineDynamicStateCreateInfo { SType = StructureType.PipelineDynamicStateCreateInfo, DynamicStateCount = 2, PDynamicStates = dynamics };
            var raster = new PipelineRasterizationStateCreateInfo { SType = StructureType.PipelineRasterizationStateCreateInfo,
                PolygonMode = PolygonMode.Fill, CullMode = shadow ? CullModeFlags.None : CullModeFlags.BackBit, FrontFace = FrontFace.CounterClockwise, LineWidth = 1 };
            var multisample = new PipelineMultisampleStateCreateInfo { SType = StructureType.PipelineMultisampleStateCreateInfo, RasterizationSamples = SampleCountFlags.Count1Bit };
            var depth = new PipelineDepthStencilStateCreateInfo { SType = StructureType.PipelineDepthStencilStateCreateInfo,
                DepthTestEnable = true, DepthWriteEnable = true, DepthCompareOp = CompareOp.LessOrEqual, MaxDepthBounds = 1 };
            var attachments = stackalloc PipelineColorBlendAttachmentState[4];
            for (var i = 0; i < 4; i++) attachments[i] = new PipelineColorBlendAttachmentState {
                ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit | ColorComponentFlags.BBit | ColorComponentFlags.ABit };
            var blend = new PipelineColorBlendStateCreateInfo { SType = StructureType.PipelineColorBlendStateCreateInfo,
                AttachmentCount = shadow ? 0u : 4u, PAttachments = shadow ? null : attachments };
            var info = new GraphicsPipelineCreateInfo { SType = StructureType.GraphicsPipelineCreateInfo, StageCount = 2, PStages = stages,
                PVertexInputState = &vertex, PInputAssemblyState = &assembly, PViewportState = &viewport, PRasterizationState = &raster,
                PMultisampleState = &multisample, PDepthStencilState = &depth, PColorBlendState = &blend, PDynamicState = &dynamicState,
                Layout = pipelineLayout, RenderPass = renderPass, Subpass = 0 };
            
            Check(vk.CreateGraphicsPipelines(device, default, 1, in info, null, out var result), "create graphics pipeline");
            return result;
        }
        finally {
            if (vert.Handle != 0) vk.DestroyShaderModule(device, vert, null);
            if (frag.Handle != 0) vk.DestroyShaderModule(device, frag, null);

            Marshal.FreeHGlobal(main);
        }
    }

    private static VertexInputAttributeDescription Attribute(uint location, Format format, string field) => new() {
        Binding = 0, Location = location, Format = format, Offset = checked((uint)Marshal.OffsetOf<PeepBillboardInstance>(field).ToInt64())
    };

    private ShaderModule LoadShader(string stage, bool shadow)
    {
        var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Shaders", shadow ? "shadow" : "object", $"peep.{stage}.spv");
        var bytes = context.Shaders.Get(path);

        fixed (byte* code = bytes) {
            var info = new ShaderModuleCreateInfo { SType = StructureType.ShaderModuleCreateInfo, CodeSize = (nuint)bytes.Length, PCode = (uint*)code };
            Check(context.Api.CreateShaderModule(context.LogicalDevice, in info, null, out var module), "create shader module");
            return module;
        }
    }

    private Texture CreateTexture(int width, int height, Format format, ReadOnlySpan<byte> data)
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        vk.GetPhysicalDeviceFormatProperties(context.PhysicalDevice, format, out var properties);
        if ((properties.OptimalTilingFeatures & FormatFeatureFlags.SampledImageBit) == 0)
            throw new NotSupportedException($"Vulkan format {format} cannot be sampled.");

        var staging = CreateBuffer((ulong)data.Length, BufferUsageFlags.TransferSrcBit);
        var texture = new Texture();
        try {
            void* mapped;
            Check(vk.MapMemory(device, staging.Memory, 0, (ulong)data.Length, 0, &mapped), "map texture staging buffer");
            try { data.CopyTo(new Span<byte>(mapped, data.Length)); }
            finally { vk.UnmapMemory(device, staging.Memory); }
            var info = new ImageCreateInfo { SType = StructureType.ImageCreateInfo, ImageType = ImageType.Type2D, Format = format,
                Extent = new Extent3D((uint)width, (uint)height, 1), MipLevels = 1, ArrayLayers = 1, Samples = SampleCountFlags.Count1Bit,
                Tiling = ImageTiling.Optimal, Usage = ImageUsageFlags.TransferDstBit | ImageUsageFlags.SampledBit, SharingMode = SharingMode.Exclusive };
            Check(vk.CreateImage(device, in info, null, out texture.Image), "create texture image");
            vk.GetImageMemoryRequirements(device, texture.Image, out var requirements);
            var allocation = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, AllocationSize = requirements.Size,
                MemoryTypeIndex = context.FindMemoryType(requirements.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit) };
            Check(vk.AllocateMemory(device, in allocation, null, out texture.Memory), "allocate texture memory");
            Check(vk.BindImageMemory(device, texture.Image, texture.Memory, 0), "bind texture memory");
            UploadTexture(texture.Image, staging.Buffer, width, height);
            var viewInfo = new ImageViewCreateInfo { SType = StructureType.ImageViewCreateInfo, Image = texture.Image,
                ViewType = ImageViewType.Type2D, Format = format, SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1) };
            Check(vk.CreateImageView(device, in viewInfo, null, out texture.View), "create texture view");
            return texture;
        }
        catch {
            DestroyTexture(ref texture);
            throw;
        }
        finally { DestroyBuffer(ref staging.Buffer, ref staging.Memory); }
    }

    private void UploadTexture(Image image, Buffer staging, int width, int height)
    {
        var vk = context.Api;
        var device = context.LogicalDevice;

        var allocate = new CommandBufferAllocateInfo {
            SType = StructureType.CommandBufferAllocateInfo,
            CommandPool = commandPool,
            Level = CommandBufferLevel.Primary,
            CommandBufferCount = 1,
        };

        Check(vk.AllocateCommandBuffers(device, in allocate, out var command), "allocate upload command buffer");
        
        try {
            var begin = new CommandBufferBeginInfo {
                SType = StructureType.CommandBufferBeginInfo,
                Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
            };

            Check(vk.BeginCommandBuffer(command, in begin), "begin texture upload");

            var barrier = new ImageMemoryBarrier {
                SType = StructureType.ImageMemoryBarrier,
                OldLayout = ImageLayout.Undefined,
                NewLayout = ImageLayout.TransferDstOptimal,
                SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
                DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
                Image = image,
                SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1),
                DstAccessMask = AccessFlags.TransferWriteBit,
            };

            vk.CmdPipelineBarrier(command, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, &barrier);
            var region = new BufferImageCopy {
                ImageSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1),
                ImageExtent = new Extent3D((uint)width, (uint)height, 1)
            };
            vk.CmdCopyBufferToImage(command, staging, image, ImageLayout.TransferDstOptimal, 1, &region);
            barrier.OldLayout = ImageLayout.TransferDstOptimal;
            barrier.NewLayout = ImageLayout.ShaderReadOnlyOptimal;
            barrier.SrcAccessMask = AccessFlags.TransferWriteBit;
            barrier.DstAccessMask = AccessFlags.ShaderReadBit;
            vk.CmdPipelineBarrier(command, PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit, 0, 0, null, 0, null, 1, &barrier);
            Check(vk.EndCommandBuffer(command), "end texture upload");
            var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &command };
            Check(vk.QueueSubmit(context.GraphicsQueue, 1, in submit, default), "submit texture upload");
            Check(vk.QueueWaitIdle(context.GraphicsQueue), "wait for texture upload");
        }
        finally {
            vk.FreeCommandBuffers(device, commandPool, 1, in command);
        }
    }

    private BufferAllocation CreateBuffer(ulong size, BufferUsageFlags usage)
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        var allocation = new BufferAllocation();

        try {
            var info = new BufferCreateInfo {
                SType = StructureType.BufferCreateInfo,
                Size = size,
                Usage = usage,
                SharingMode = SharingMode.Exclusive,
            };

            Check(vk.CreateBuffer(device, in info, null, out allocation.Buffer), "create buffer");
            vk.GetBufferMemoryRequirements(device, allocation.Buffer, out var requirements);

            var memory = new MemoryAllocateInfo {
                SType = StructureType.MemoryAllocateInfo,
                AllocationSize = requirements.Size,
                MemoryTypeIndex = context.FindMemoryType(requirements.MemoryTypeBits, MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit),
            };

            Check(vk.AllocateMemory(device, in memory, null, out allocation.Memory), "allocate buffer memory");
            Check(vk.BindBufferMemory(device, allocation.Buffer, allocation.Memory, 0), "bind buffer memory");
            return allocation;
        }
        catch {
            DestroyBuffer(ref allocation.Buffer, ref allocation.Memory);
            throw;
        }
    }

    private void DestroyBuffer(ref Buffer buffer, ref DeviceMemory memory)
    {
        var vk = context.Api;
        var device = context.LogicalDevice;

        if (buffer.Handle != 0) vk.DestroyBuffer(device, buffer, null);
        if (memory.Handle != 0) vk.FreeMemory(device, memory, null);

        buffer = default;
        memory = default;
    }

    private void DestroyTexture(ref Texture texture)
    {
        var vk = context.Api;
        var device = context.LogicalDevice;

        if (texture.View.Handle != 0) vk.DestroyImageView(device, texture.View, null);
        if (texture.Image.Handle != 0) vk.DestroyImage(device, texture.Image, null);
        if (texture.Memory.Handle != 0) vk.FreeMemory(device, texture.Memory, null);

        texture = default;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;

        if (context.LogicalDevice.Handle == 0) return;

        var vk = context.Api;
        var device = context.LogicalDevice;
        foreach (var frame in frames) DestroyBuffer(ref frame.Buffer, ref frame.Memory);

        if (ownsPipeline && pipeline.Handle != 0) vk.DestroyPipeline(device, pipeline, null);
        if (ownsPipeline && shadowPipeline.Handle != 0) vk.DestroyPipeline(device, shadowPipeline, null);
        if (ownsPipeline && pipelineLayout.Handle != 0) vk.DestroyPipelineLayout(device, pipelineLayout, null);
        if (descriptorPool.Handle != 0) vk.DestroyDescriptorPool(device, descriptorPool, null);

        DestroyTexture(ref atlas);
        DestroyTexture(ref accessoryAtlas);
        DestroyTexture(ref palette);

        if (ownsPipeline && textureLayout.Handle != 0) vk.DestroyDescriptorSetLayout(device, textureLayout, null);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(disposed, this);

    private static void Check(Result result, string operation)
    {
        if (result != Result.Success) throw new InvalidOperationException($"Vulkan failed to {operation}: {result}.");
    }

    private sealed class FrameBuffer
    {
        public Buffer Buffer;
        public DeviceMemory Memory;
        public ulong Capacity;
        public uint Count;
    }

    private struct BufferAllocation
    {
        public Buffer Buffer;
        public DeviceMemory Memory;
    }

    private struct Texture
    {
        public Image Image;
        public DeviceMemory Memory;
        public ImageView View;
    }
}
