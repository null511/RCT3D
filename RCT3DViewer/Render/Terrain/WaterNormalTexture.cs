using Silk.NET.Vulkan;
using StbImageSharp;
using System.Runtime.InteropServices;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace RCT3D.Render.Terrain;

internal sealed unsafe class WaterNormalTexture : IDisposable
{
    private readonly VulkanDeviceContext context;
    private Image image;
    private DeviceMemory memory;
    public ImageView View { get; private set; }
    public Sampler Sampler { get; private set; }

    public WaterNormalTexture(VulkanDeviceContext context, CommandPool commandPool)
    {
        this.context = context;
        var vk = context.Api;
        var device = context.LogicalDevice;
        Buffer staging = default;
        DeviceMemory stagingMemory = default;
        CommandBuffer command = default;
        try {
            using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Assets", "Water", "normal.png"));
            var decoded = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            if (decoded.Width <= 0 || decoded.Height <= 0 || decoded.Data.Length != checked(decoded.Width * decoded.Height * 4))
                throw new InvalidDataException("Invalid water normal texture dimensions or pixel data.");

            var pixels = new List<byte>();
            var copies = new List<BufferImageCopy>();
            var width = decoded.Width;
            var height = decoded.Height;
            var levelPixels = decoded.Data;
            while (true) {
                copies.Add(new BufferImageCopy {
                    BufferOffset = (ulong)pixels.Count,
                    ImageSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, (uint)copies.Count, 0, 1),
                    ImageExtent = new Extent3D((uint)width, (uint)height, 1),
                });
                pixels.AddRange(levelPixels);
                if (width == 1 && height == 1) break;
                var nextWidth = Math.Max(1, width / 2);
                var nextHeight = Math.Max(1, height / 2);
                var next = new byte[nextWidth * nextHeight * 4];
                for (var y = 0; y < nextHeight; y++)
                    for (var x = 0; x < nextWidth; x++)
                        for (var channel = 0; channel < 4; channel++) {
                            var sum = 0;
                            for (var dy = 0; dy < 2; dy++)
                                for (var dx = 0; dx < 2; dx++)
                                    sum += levelPixels[((2 * y + dy) % height * width + (2 * x + dx) % width) * 4 + channel];
                            next[(y * nextWidth + x) * 4 + channel] = (byte)((sum + 2) / 4);
                        }
                width = nextWidth;
                height = nextHeight;
                levelPixels = next;
            }

            var bufferInfo = new BufferCreateInfo {
                SType = StructureType.BufferCreateInfo, Size = (ulong)pixels.Count,
                Usage = BufferUsageFlags.TransferSrcBit, SharingMode = SharingMode.Exclusive,
            };
            Check(vk.CreateBuffer(device, in bufferInfo, null, out staging), "create staging buffer");
            vk.GetBufferMemoryRequirements(device, staging, out var bufferRequirements);
            var allocation = new MemoryAllocateInfo {
                SType = StructureType.MemoryAllocateInfo, AllocationSize = bufferRequirements.Size,
                MemoryTypeIndex = context.FindMemoryType(bufferRequirements.MemoryTypeBits,
                    MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit),
            };
            Check(vk.AllocateMemory(device, in allocation, null, out stagingMemory), "allocate staging memory");
            Check(vk.BindBufferMemory(device, staging, stagingMemory, 0), "bind staging memory");
            void* mapped;
            Check(vk.MapMemory(device, stagingMemory, 0, (ulong)pixels.Count, 0, &mapped), "map staging memory");
            Marshal.Copy(pixels.ToArray(), 0, (IntPtr)mapped, pixels.Count);
            vk.UnmapMemory(device, stagingMemory);

            var imageInfo = new ImageCreateInfo {
                SType = StructureType.ImageCreateInfo, ImageType = ImageType.Type2D,
                Format = Format.R8G8B8A8Unorm,
                Extent = new Extent3D((uint)decoded.Width, (uint)decoded.Height, 1),
                MipLevels = (uint)copies.Count, ArrayLayers = 1, Samples = SampleCountFlags.Count1Bit,
                Tiling = ImageTiling.Optimal, Usage = ImageUsageFlags.TransferDstBit | ImageUsageFlags.SampledBit,
                SharingMode = SharingMode.Exclusive, InitialLayout = ImageLayout.Undefined,
            };
            Check(vk.CreateImage(device, in imageInfo, null, out image), "create image");
            vk.GetImageMemoryRequirements(device, image, out var imageRequirements);
            allocation.AllocationSize = imageRequirements.Size;
            allocation.MemoryTypeIndex = context.FindMemoryType(imageRequirements.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit);
            Check(vk.AllocateMemory(device, in allocation, null, out memory), "allocate image memory");
            Check(vk.BindImageMemory(device, image, memory, 0), "bind image memory");

            var commandAllocation = new CommandBufferAllocateInfo {
                SType = StructureType.CommandBufferAllocateInfo, CommandPool = commandPool,
                Level = CommandBufferLevel.Primary, CommandBufferCount = 1,
            };
            Check(vk.AllocateCommandBuffers(device, in commandAllocation, out command), "allocate upload command");
            var begin = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit };
            Check(vk.BeginCommandBuffer(command, in begin), "begin upload");
            var barrier = new ImageMemoryBarrier {
                SType = StructureType.ImageMemoryBarrier, Image = image,
                OldLayout = ImageLayout.Undefined, NewLayout = ImageLayout.TransferDstOptimal,
                SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
                SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, (uint)copies.Count, 0, 1),
                DstAccessMask = AccessFlags.TransferWriteBit,
            };
            vk.CmdPipelineBarrier(command, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, &barrier);
            var regions = copies.ToArray();
            fixed (BufferImageCopy* copy = regions)
                vk.CmdCopyBufferToImage(command, staging, image, ImageLayout.TransferDstOptimal, (uint)regions.Length, copy);
            barrier.OldLayout = ImageLayout.TransferDstOptimal;
            barrier.NewLayout = ImageLayout.ShaderReadOnlyOptimal;
            barrier.SrcAccessMask = AccessFlags.TransferWriteBit;
            barrier.DstAccessMask = AccessFlags.ShaderReadBit;
            vk.CmdPipelineBarrier(command, PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit, 0, 0, null, 0, null, 1, &barrier);
            Check(vk.EndCommandBuffer(command), "end upload");
            var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &command };
            Check(vk.QueueSubmit(context.GraphicsQueue, 1, in submit, default), "submit upload");
            Check(vk.QueueWaitIdle(context.GraphicsQueue), "wait for upload");

            var viewInfo = new ImageViewCreateInfo {
                SType = StructureType.ImageViewCreateInfo, Image = image, ViewType = ImageViewType.Type2D,
                Format = Format.R8G8B8A8Unorm, SubresourceRange = barrier.SubresourceRange,
            };
            Check(vk.CreateImageView(device, in viewInfo, null, out var view), "create image view");
            View = view;
            var samplerInfo = new SamplerCreateInfo {
                SType = StructureType.SamplerCreateInfo, MagFilter = Filter.Linear, MinFilter = Filter.Linear,
                MipmapMode = SamplerMipmapMode.Linear,
                AddressModeU = SamplerAddressMode.Repeat, AddressModeV = SamplerAddressMode.Repeat, AddressModeW = SamplerAddressMode.Repeat,
                MaxAnisotropy = 1, MaxLod = copies.Count - 1,
            };
            Check(vk.CreateSampler(device, in samplerInfo, null, out var sampler), "create sampler");
            Sampler = sampler;
        }
        catch {
            Dispose();
            throw;
        }
        finally {
            if (command.Handle != 0) vk.FreeCommandBuffers(device, commandPool, 1, &command);
            if (staging.Handle != 0) vk.DestroyBuffer(device, staging, null);
            if (stagingMemory.Handle != 0) vk.FreeMemory(device, stagingMemory, null);
        }
    }

    private static void Check(Result result, string operation)
    {
        if (result != Result.Success)
            throw new InvalidOperationException($"Water normal texture: failed to {operation}: {result}.");
    }

    public void Dispose()
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        if (Sampler.Handle != 0) vk.DestroySampler(device, Sampler, null);
        if (View.Handle != 0) vk.DestroyImageView(device, View, null);
        if (image.Handle != 0) vk.DestroyImage(device, image, null);
        if (memory.Handle != 0) vk.FreeMemory(device, memory, null);
        Sampler = default;
        View = default;
        image = default;
        memory = default;
    }
}
