using Silk.NET.Maths;
using Silk.NET.Vulkan;
using System.Numerics;

namespace RCT3D.Render.Shaders;

internal sealed unsafe class RainSceneResources : IDisposable
{
    private const int MaximumMipLevels = 6;
    private readonly VulkanDeviceContext context;
    private readonly Extent2D extent;
    private readonly ImageView[] mipViews;
    private Image image;
    private DeviceMemory memory;
    private ImageView view;
    private Sampler sampler;
    private Sampler shadowSampler;
    private DescriptorSetLayout sampleLayout;
    private DescriptorPool descriptorPool;
    private ComputePassResources? blur;
    private bool disposed;

    public DescriptorSet DescriptorSet { get; private set; }

    public RainSceneResources(VulkanDeviceContext context, Extent2D extent, ImageView scene, DescriptorSetLayout uniformLayout, ImageView shadowDepth, ImageView skyTransmit, ImageView skyIrradiance)
    {
        if (extent.Width == 0 || extent.Height == 0)
            throw new ArgumentOutOfRangeException(nameof(extent));

        this.context = context;
        this.extent = extent;
        var levelCount = Math.Min(MaximumMipLevels, (int)BitOperations.Log2(Math.Max(extent.Width, extent.Height)) + 1);
        mipViews = new ImageView[levelCount];
        try {
            CreateImage();
            CreateSamplingDescriptors(shadowDepth, skyTransmit, skyIrradiance);
            var inputs = new ImageView[levelCount][];
            var outputs = new ImageView[levelCount];
            var layouts = new ImageLayout[levelCount][];
            for (var level = 0; level < levelCount; level++) {
                inputs[level] = [level == 0 ? scene : mipViews[level - 1]];
                outputs[level] = mipViews[level];
                layouts[level] = [level == 0 ? ImageLayout.ShaderReadOnlyOptimal : ImageLayout.General];
            }
            blur = new ComputePassResources(context, "post/rain_blur", uniformLayout, inputs, outputs, layouts);
        }
        catch {
            Dispose();
            throw;
        }
    }

    public static DescriptorSetLayout CreateSampleLayout(VulkanDeviceContext context)
    {
        var bindings = stackalloc DescriptorSetLayoutBinding[6] {
            new() { Binding = 0, DescriptorType = DescriptorType.SampledImage, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit },
            new() { Binding = 1, DescriptorType = DescriptorType.Sampler, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit },
            new() { Binding = 2, DescriptorType = DescriptorType.SampledImage, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit },
            new() { Binding = 3, DescriptorType = DescriptorType.Sampler, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit },
            new() { Binding = 4, DescriptorType = DescriptorType.SampledImage, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit },
            new() { Binding = 5, DescriptorType = DescriptorType.SampledImage, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit },
        };
        var info = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 6, PBindings = bindings };
        Check(context.Api.CreateDescriptorSetLayout(context.LogicalDevice, in info, null, out var layout), "rain scene descriptor layout");
        return layout;
    }

    private void CreateImage()
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        var info = new ImageCreateInfo {
            SType = StructureType.ImageCreateInfo,
            ImageType = ImageType.Type2D,
            Format = Format.R16G16B16A16Sfloat,
            Extent = new Extent3D(extent.Width, extent.Height, 1),
            MipLevels = (uint)mipViews.Length,
            ArrayLayers = 1,
            Samples = SampleCountFlags.Count1Bit,
            Tiling = ImageTiling.Optimal,
            Usage = ImageUsageFlags.SampledBit | ImageUsageFlags.StorageBit,
            SharingMode = SharingMode.Exclusive,
            InitialLayout = ImageLayout.Undefined,
        };
        Check(vk.CreateImage(device, in info, null, out image), "rain scene image");
        vk.GetImageMemoryRequirements(device, image, out var requirements);
        var allocation = new MemoryAllocateInfo {
            SType = StructureType.MemoryAllocateInfo,
            AllocationSize = requirements.Size,
            MemoryTypeIndex = context.FindMemoryType(requirements.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit),
        };
        Check(vk.AllocateMemory(device, in allocation, null, out memory), "rain scene memory");
        Check(vk.BindImageMemory(device, image, memory, 0), "rain scene memory binding");
        for (var level = 0; level < mipViews.Length; level++) {
            var mipInfo = new ImageViewCreateInfo {
                SType = StructureType.ImageViewCreateInfo,
                Image = image,
                ViewType = ImageViewType.Type2D,
                Format = info.Format,
                SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, (uint)level, 1, 0, 1),
            };
            Check(vk.CreateImageView(device, in mipInfo, null, out mipViews[level]), "rain scene mip view");
        }
        var viewInfo = new ImageViewCreateInfo {
            SType = StructureType.ImageViewCreateInfo,
            Image = image,
            ViewType = ImageViewType.Type2D,
            Format = info.Format,
            SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, (uint)mipViews.Length, 0, 1),
        };
        Check(vk.CreateImageView(device, in viewInfo, null, out view), "rain scene view");
    }

    private void CreateSamplingDescriptors(ImageView shadowDepth, ImageView skyTransmit, ImageView skyIrradiance)
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        sampleLayout = CreateSampleLayout(context);
        var samplerInfo = new SamplerCreateInfo {
            SType = StructureType.SamplerCreateInfo,
            MagFilter = Filter.Linear,
            MinFilter = Filter.Linear,
            MipmapMode = SamplerMipmapMode.Linear,
            AddressModeU = SamplerAddressMode.ClampToEdge,
            AddressModeV = SamplerAddressMode.ClampToEdge,
            AddressModeW = SamplerAddressMode.ClampToEdge,
            MaxAnisotropy = 1.0f,
            MinLod = 0.0f,
            MaxLod = mipViews.Length - 1,
        };
        Check(vk.CreateSampler(device, in samplerInfo, null, out sampler), "rain scene sampler");
        var shadowSamplerInfo = new SamplerCreateInfo {
            SType = StructureType.SamplerCreateInfo,
            MagFilter = Filter.Linear,
            MinFilter = Filter.Linear,
            MipmapMode = SamplerMipmapMode.Nearest,
            AddressModeU = SamplerAddressMode.ClampToBorder,
            AddressModeV = SamplerAddressMode.ClampToBorder,
            AddressModeW = SamplerAddressMode.ClampToBorder,
            MaxAnisotropy = 1.0f,
            CompareEnable = true,
            CompareOp = CompareOp.LessOrEqual,
            MinLod = 0.0f,
            MaxLod = 0.0f,
            BorderColor = BorderColor.FloatOpaqueWhite,
        };
        Check(vk.CreateSampler(device, in shadowSamplerInfo, null, out shadowSampler), "rain shadow sampler");
        var sizes = stackalloc DescriptorPoolSize[2] {
            new() { Type = DescriptorType.SampledImage, DescriptorCount = 4 },
            new() { Type = DescriptorType.Sampler, DescriptorCount = 2 },
        };
        var poolInfo = new DescriptorPoolCreateInfo {
            SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 2, PPoolSizes = sizes,
        };
        Check(vk.CreateDescriptorPool(device, in poolInfo, null, out descriptorPool), "rain scene descriptor pool");
        var layout = sampleLayout;
        var allocate = new DescriptorSetAllocateInfo {
            SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = descriptorPool, DescriptorSetCount = 1, PSetLayouts = &layout,
        };
        Check(vk.AllocateDescriptorSets(device, in allocate, out var set), "rain scene descriptor set");
        DescriptorSet = set;
        var imageInfo = new DescriptorImageInfo { ImageView = view, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
        var samplerDescriptor = new DescriptorImageInfo { Sampler = sampler };
        var shadowInfo = new DescriptorImageInfo { ImageView = shadowDepth, ImageLayout = ImageLayout.DepthStencilReadOnlyOptimal };
        var shadowSamplerDescriptor = new DescriptorImageInfo { Sampler = shadowSampler };
        var transmitInfo = new DescriptorImageInfo { ImageView = skyTransmit, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
        var irradianceInfo = new DescriptorImageInfo { ImageView = skyIrradiance, ImageLayout = ImageLayout.General };
        var writes = stackalloc WriteDescriptorSet[6] {
            new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &imageInfo },
            new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 1, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &samplerDescriptor },
            new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 2, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &shadowInfo },
            new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 3, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &shadowSamplerDescriptor },
            new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 4, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &transmitInfo },
            new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 5, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &irradianceInfo },
        };
        vk.UpdateDescriptorSets(device, 6, writes, 0, null);
    }

    public void Record(CommandBuffer commandBuffer, DescriptorSet uniforms)
    {
        // Every mip is overwritten; discard old contents while waiting for earlier readers.
        Barrier(commandBuffer, ImageLayout.Undefined, ImageLayout.General, 0, (uint)mipViews.Length,
            PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit,
            PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderWriteBit);
        for (var level = 0; level < mipViews.Length; level++) {
            blur!.Dispatch(commandBuffer, level, uniforms,
                new Vector2D<uint>(Math.Max(1u, extent.Width >> level), Math.Max(1u, extent.Height >> level)));
            Barrier(commandBuffer, ImageLayout.General, ImageLayout.General, (uint)level, 1,
                PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderWriteBit,
                PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderReadBit);
        }
        Barrier(commandBuffer, ImageLayout.General, ImageLayout.ShaderReadOnlyOptimal, 0, (uint)mipViews.Length,
            PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderWriteBit | AccessFlags.ShaderReadBit,
            PipelineStageFlags.FragmentShaderBit, AccessFlags.ShaderReadBit);
    }

    private void Barrier(CommandBuffer commandBuffer, ImageLayout oldLayout, ImageLayout newLayout, uint firstLevel, uint levelCount,
        PipelineStageFlags sourceStage, AccessFlags sourceAccess, PipelineStageFlags destinationStage, AccessFlags destinationAccess)
    {
        var barrier = new ImageMemoryBarrier {
            SType = StructureType.ImageMemoryBarrier, Image = image,
            OldLayout = oldLayout, NewLayout = newLayout,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, firstLevel, levelCount, 0, 1),
            SrcAccessMask = sourceAccess, DstAccessMask = destinationAccess,
        };
        context.Api.CmdPipelineBarrier(commandBuffer, sourceStage, destinationStage, 0, 0, null, 0, null, 1, &barrier);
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
        blur?.Dispose();
        if (descriptorPool.Handle != 0) vk.DestroyDescriptorPool(device, descriptorPool, null);
        if (sampleLayout.Handle != 0) vk.DestroyDescriptorSetLayout(device, sampleLayout, null);
        if (sampler.Handle != 0) vk.DestroySampler(device, sampler, null);
        if (shadowSampler.Handle != 0) vk.DestroySampler(device, shadowSampler, null);
        if (view.Handle != 0) vk.DestroyImageView(device, view, null);
        foreach (var mip in mipViews)
            if (mip.Handle != 0) vk.DestroyImageView(device, mip, null);
        if (image.Handle != 0) vk.DestroyImage(device, image, null);
        if (memory.Handle != 0) vk.FreeMemory(device, memory, null);
    }
}
