using Silk.NET.Vulkan;

namespace RCT3D.Render.Shaders;

internal sealed unsafe class WeatherDepthTargets : IDisposable
{
    public const uint Resolution = 1024;
    private readonly VulkanDeviceContext context;
    private Image image;
    private DeviceMemory memory;
    private ImageView view;
    private Framebuffer framebuffer;
    private Sampler sampler;
    private Sampler comparisonSampler;
    private bool disposed;

    public Image Image => image;
    public ImageView View => view;
    public Framebuffer Framebuffer => framebuffer;
    public Sampler Sampler => sampler;
    public Sampler ComparisonSampler => comparisonSampler;
    public RenderPass RenderPass => context.ShadowPass.RenderPass;
    public Format DepthFormat => context.DeferredPasses.DepthFormat;
    public Extent2D Extent { get; } = new(Resolution, Resolution);

    public WeatherDepthTargets(VulkanDeviceContext context)
    {
        this.context = context;
        try {
            CreateImage();
            CreateFramebuffer();
            CreateSampler();
        }
        catch {
            Dispose();
            throw;
        }
    }

    private void CreateImage()
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        var info = new ImageCreateInfo {
            SType = StructureType.ImageCreateInfo,
            ImageType = ImageType.Type2D,
            Extent = new Extent3D(Resolution, Resolution, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Format = DepthFormat,
            Tiling = ImageTiling.Optimal,
            InitialLayout = ImageLayout.Undefined,
            Usage = ImageUsageFlags.DepthStencilAttachmentBit | ImageUsageFlags.SampledBit,
            Samples = SampleCountFlags.Count1Bit,
            SharingMode = SharingMode.Exclusive,
        };
        Check(vk.CreateImage(device, in info, null, out image), "weather depth image");
        vk.GetImageMemoryRequirements(device, image, out var requirements);
        var allocation = new MemoryAllocateInfo {
            SType = StructureType.MemoryAllocateInfo,
            AllocationSize = requirements.Size,
            MemoryTypeIndex = context.FindMemoryType(requirements.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit),
        };
        Check(vk.AllocateMemory(device, in allocation, null, out memory), "weather depth image memory");
        Check(vk.BindImageMemory(device, image, memory, 0), "weather depth image memory binding");
        var viewInfo = new ImageViewCreateInfo {
            SType = StructureType.ImageViewCreateInfo,
            Image = image,
            ViewType = ImageViewType.Type2D,
            Format = DepthFormat,
            SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.DepthBit, 0, 1, 0, 1),
        };
        Check(vk.CreateImageView(device, in viewInfo, null, out view), "weather depth image view");
    }

    private void CreateFramebuffer()
    {
        var attachment = view;
        var info = new FramebufferCreateInfo {
            SType = StructureType.FramebufferCreateInfo,
            RenderPass = RenderPass,
            AttachmentCount = 1,
            PAttachments = &attachment,
            Width = Resolution,
            Height = Resolution,
            Layers = 1,
        };
        Check(context.Api.CreateFramebuffer(context.LogicalDevice, in info, null, out framebuffer), "weather depth framebuffer");
    }

    private void CreateSampler()
    {
        var info = new SamplerCreateInfo {
            SType = StructureType.SamplerCreateInfo,
            MagFilter = Filter.Linear,
            MinFilter = Filter.Linear,
            MipmapMode = SamplerMipmapMode.Nearest,
            AddressModeU = SamplerAddressMode.ClampToBorder,
            AddressModeV = SamplerAddressMode.ClampToBorder,
            AddressModeW = SamplerAddressMode.ClampToBorder,
            MipLodBias = 0.0f,
            AnisotropyEnable = false,
            MaxAnisotropy = 1.0f,
            CompareEnable = false,
            MinLod = 0.0f,
            MaxLod = 0.0f,
            BorderColor = BorderColor.FloatOpaqueWhite,
            UnnormalizedCoordinates = false,
        };
        Check(context.Api.CreateSampler(context.LogicalDevice, in info, null, out sampler), "weather depth sampler");
        info.CompareEnable = true;
        info.CompareOp = CompareOp.LessOrEqual;
        Check(context.Api.CreateSampler(context.LogicalDevice, in info, null, out comparisonSampler), "weather depth comparison sampler");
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
        if (sampler.Handle != 0) vk.DestroySampler(device, sampler, null);
        if (comparisonSampler.Handle != 0) vk.DestroySampler(device, comparisonSampler, null);
        if (framebuffer.Handle != 0) vk.DestroyFramebuffer(device, framebuffer, null);
        if (view.Handle != 0) vk.DestroyImageView(device, view, null);
        if (image.Handle != 0) vk.DestroyImage(device, image, null);
        if (memory.Handle != 0) vk.FreeMemory(device, memory, null);
        sampler = default;
        framebuffer = default;
        view = default;
        image = default;
        memory = default;
    }
}
