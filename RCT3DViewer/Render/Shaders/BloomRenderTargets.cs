using Silk.NET.Maths;
using Silk.NET.Vulkan;

namespace RCT3D.Render.Shaders;

internal sealed unsafe class BloomRenderTargets : IDisposable
{
    private readonly VulkanDeviceContext context;
    private Image image;
    private DeviceMemory memory;
    private readonly ImageView[] views;

    public Image Image => image;
    public int LevelCount => views.Length;
    public Vector2D<uint> BaseExtent { get; }
    public ImageView View(int level) => views[level];
    public Vector2D<uint> Extent(int level) => new(Math.Max(1u, BaseExtent.X >> level), Math.Max(1u, BaseExtent.Y >> level));

    public BloomRenderTargets(VulkanDeviceContext context, Extent2D extent)
    {
        this.context = context;
        BaseExtent = new Vector2D<uint>((extent.Width + 1) / 2, (extent.Height + 1) / 2);
        var minimum = Math.Min(extent.Width, extent.Height);
        var levels = minimum == 0 ? 0 : Math.Clamp((int)System.Numerics.BitOperations.Log2(minimum) - 1, 0, 8);
        views = new ImageView[levels];
        if (levels == 0) return;

        var vk = context.Api;
        var info = new ImageCreateInfo {
            SType = StructureType.ImageCreateInfo,
            ImageType = ImageType.Type2D,
            Format = Format.R16G16B16A16Sfloat,
            Extent = new Extent3D(BaseExtent.X, BaseExtent.Y, 1),
            MipLevels = (uint)levels,
            ArrayLayers = 1,
            Samples = SampleCountFlags.Count1Bit,
            Tiling = ImageTiling.Optimal,
            Usage = ImageUsageFlags.SampledBit | ImageUsageFlags.StorageBit,
            SharingMode = SharingMode.Exclusive,
            InitialLayout = ImageLayout.Undefined,
        };

        try {
            Check(vk.CreateImage(context.LogicalDevice, in info, null, out image), "bloom image");
            vk.GetImageMemoryRequirements(context.LogicalDevice, image, out var requirements);
            var allocation = new MemoryAllocateInfo {
                SType = StructureType.MemoryAllocateInfo,
                AllocationSize = requirements.Size,
                MemoryTypeIndex = context.FindMemoryType(requirements.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit),
            };
            Check(vk.AllocateMemory(context.LogicalDevice, in allocation, null, out memory), "bloom image memory");
            Check(vk.BindImageMemory(context.LogicalDevice, image, memory, 0), "bloom image memory binding");
            for (var level = 0; level < levels; level++) {
                var view = new ImageViewCreateInfo {
                    SType = StructureType.ImageViewCreateInfo,
                    Image = image,
                    ViewType = ImageViewType.Type2D,
                    Format = info.Format,
                    SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, (uint)level, 1, 0, 1),
                };
                Check(vk.CreateImageView(context.LogicalDevice, in view, null, out views[level]), "bloom mip view");
            }
        }
        catch {
            Dispose();
            throw;
        }
    }

    private static void Check(Result result, string operation)
    {
        if (result != Result.Success) throw new InvalidOperationException($"Failed to create {operation}: {result}.");
    }

    public void Dispose()
    {
        var vk = context.Api;
        foreach (var view in views)
            if (view.Handle != 0) vk.DestroyImageView(context.LogicalDevice, view, null);
        Array.Clear(views);
        if (image.Handle != 0) vk.DestroyImage(context.LogicalDevice, image, null);
        if (memory.Handle != 0) vk.FreeMemory(context.LogicalDevice, memory, null);
        image = default;
        memory = default;
    }
}
