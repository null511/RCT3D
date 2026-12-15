using System.Numerics;
using Silk.NET.Maths;
using Silk.NET.Vulkan;

namespace RCT3D.Render.Shaders;

internal sealed unsafe class SsaoRenderTargets : IDisposable
{
    private const ImageUsageFlags Usage = ImageUsageFlags.SampledBit | ImageUsageFlags.StorageBit;
    private readonly VulkanDeviceContext context;
    private readonly List<ImageView> views = new();
    private readonly List<(Image Image, DeviceMemory Memory)> allocations = new();
    private readonly Extent2D extent;

    public Image Depth { get; }
    public ImageView DepthView { get; }
    public ImageView[] DepthLevels { get; }
    public Image Working { get; }
    public ImageView WorkingView { get; }
    public Image Visibility { get; }
    public ImageView VisibilityView { get; }
    public bool Initialized { get; set; }

    public Vector2D<uint> LevelExtent(int level) => new(Math.Max(1u, extent.Width >> level), Math.Max(1u, extent.Height >> level));

    public static bool SupportsFormats(VulkanDeviceContext context)
    {
        const FormatFeatureFlags required = FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.StorageImageBit;
        foreach (var format in new[] { Format.R32Sfloat, Format.R32Uint, Format.R16Sfloat }) {
            context.Api.GetPhysicalDeviceFormatProperties(context.PhysicalDevice, format, out var properties);
            if ((properties.OptimalTilingFeatures & required) != required) return false;
        }
        return true;
    }

    public SsaoRenderTargets(VulkanDeviceContext context, Extent2D extent)
    {
        this.context = context;
        this.extent = extent;
        DepthLevels = new ImageView[Math.Min(5, 1 + BitOperations.Log2(Math.Max(extent.Width, extent.Height)))];
        try {
            Depth = CreateImage(Format.R32Sfloat, (uint)DepthLevels.Length);
            DepthView = CreateView(Depth, Format.R32Sfloat, 0, (uint)DepthLevels.Length);
            for (var level = 0; level < DepthLevels.Length; level++)
                DepthLevels[level] = CreateView(Depth, Format.R32Sfloat, (uint)level, 1);

            Working = CreateImage(Format.R32Uint, 1);
            WorkingView = CreateView(Working, Format.R32Uint, 0, 1);
            Visibility = CreateImage(Format.R16Sfloat, 1);
            VisibilityView = CreateView(Visibility, Format.R16Sfloat, 0, 1);
            context.NameSsaoImage(Visibility);
        }
        catch {
            Dispose();
            throw;
        }
    }

    private Image CreateImage(Format format, uint levels)
    {
        var info = new ImageCreateInfo {
            SType = StructureType.ImageCreateInfo,
            ImageType = ImageType.Type2D,
            Format = format,
            Extent = new Extent3D(extent.Width, extent.Height, 1),
            MipLevels = levels,
            ArrayLayers = 1,
            Samples = SampleCountFlags.Count1Bit,
            Tiling = ImageTiling.Optimal,
            Usage = Usage,
            SharingMode = SharingMode.Exclusive,
            InitialLayout = ImageLayout.Undefined,
        };
        var vk = context.Api;
        var device = context.LogicalDevice;
        Check(vk.CreateImage(device, in info, null, out var image), $"{format} image creation");
        DeviceMemory memory = default;
        try {
            vk.GetImageMemoryRequirements(device, image, out var requirements);
            var allocation = new MemoryAllocateInfo {
                SType = StructureType.MemoryAllocateInfo,
                AllocationSize = requirements.Size,
                MemoryTypeIndex = context.FindMemoryType(requirements.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit),
            };
            Check(vk.AllocateMemory(device, in allocation, null, out memory), $"{format} memory allocation");
            Check(vk.BindImageMemory(device, image, memory, 0), $"{format} memory binding");
        }
        catch {
            vk.DestroyImage(device, image, null);
            if (memory.Handle != 0) vk.FreeMemory(device, memory, null);
            throw;
        }
        allocations.Add((image, memory));
        return image;
    }

    private ImageView CreateView(Image image, Format format, uint level, uint count)
    {
        var info = new ImageViewCreateInfo {
            SType = StructureType.ImageViewCreateInfo,
            Image = image,
            ViewType = ImageViewType.Type2D,
            Format = format,
            SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, level, count, 0, 1),
        };
        Check(context.Api.CreateImageView(context.LogicalDevice, in info, null, out var view), $"{format} view creation");
        views.Add(view);
        return view;
    }

    private static void Check(Result result, string operation)
    {
        if (result != Result.Success) throw new InvalidOperationException($"SSAO {operation} failed: {result}.");
    }

    public void Dispose()
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        foreach (var view in views) vk.DestroyImageView(device, view, null);
        foreach (var (image, memory) in allocations) {
            vk.DestroyImage(device, image, null);
            vk.FreeMemory(device, memory, null);
        }
        views.Clear();
        allocations.Clear();
    }
}