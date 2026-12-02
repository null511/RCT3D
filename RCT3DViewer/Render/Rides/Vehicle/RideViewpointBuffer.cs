using RCT3D.Render.Rides.Tracks;
using Silk.NET.Vulkan;
using System.Runtime.InteropServices;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace RCT3D.Render.Rides.Vehicle;

internal sealed unsafe class RideViewpointBuffer(VulkanDeviceContext context, int frameCount) : IDisposable
{
    private readonly FrameBuffer[] frames = Enumerable.Range(0, frameCount).Select(_ => new FrameBuffer()).ToArray();

    public Buffer VertexBuffer { get; private set; }
    public uint VertexCount { get; private set; }

    public void Upload(ReadOnlySpan<TrackVertex> vertices, uint currentFrame)
    {
        VertexCount = 0;
        if (vertices.IsEmpty) return;

        var frame = frames[checked((int)currentFrame)];
        var size = checked((ulong)Marshal.SizeOf<TrackVertex>() * (ulong)vertices.Length);
        if (size > frame.Capacity) {
            var capacity = Math.Max(size, frame.Capacity * 2);
            Clear(frame);
            var info = new BufferCreateInfo {
                SType = StructureType.BufferCreateInfo, Size = capacity,
                Usage = BufferUsageFlags.VertexBufferBit, SharingMode = SharingMode.Exclusive
            };
            if (context.Api.CreateBuffer(context.LogicalDevice, in info, null, out frame.Buffer) != Result.Success)
                throw new InvalidOperationException("Could not create the ride viewpoint vertex buffer.");

            try {
                context.Api.GetBufferMemoryRequirements(context.LogicalDevice, frame.Buffer, out var requirements);
                var allocation = new MemoryAllocateInfo {
                    SType = StructureType.MemoryAllocateInfo,
                    AllocationSize = requirements.Size,
                    MemoryTypeIndex = context.FindMemoryType(requirements.MemoryTypeBits,
                        MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit)
                };
                if (context.Api.AllocateMemory(context.LogicalDevice, in allocation, null, out frame.Memory) != Result.Success)
                    throw new InvalidOperationException("Could not allocate ride viewpoint vertex memory.");
                if (context.Api.BindBufferMemory(context.LogicalDevice, frame.Buffer, frame.Memory, 0) != Result.Success)
                    throw new InvalidOperationException("Could not bind ride viewpoint vertex memory.");
                frame.Capacity = capacity;
            }
            catch {
                Clear(frame);
                throw;
            }
        }

        void* data;
        if (context.Api.MapMemory(context.LogicalDevice, frame.Memory, 0, size, 0, &data) != Result.Success)
            throw new InvalidOperationException("Could not map ride viewpoint vertex memory.");
        vertices.CopyTo(new Span<TrackVertex>(data, vertices.Length));
        context.Api.UnmapMemory(context.LogicalDevice, frame.Memory);
        VertexBuffer = frame.Buffer;
        VertexCount = checked((uint)vertices.Length);
    }

    private void Clear(FrameBuffer frame)
    {
        if (frame.Buffer.Handle != 0)
            context.Api.DestroyBuffer(context.LogicalDevice, frame.Buffer, null);
        if (frame.Memory.Handle != 0)
            context.Api.FreeMemory(context.LogicalDevice, frame.Memory, null);
        frame.Buffer = default;
        frame.Memory = default;
        frame.Capacity = 0;
    }

    public void Dispose()
    {
        foreach (var frame in frames)
            Clear(frame);
        VertexBuffer = default;
        VertexCount = 0;
    }

    private sealed class FrameBuffer
    {
        public Buffer Buffer;
        public DeviceMemory Memory;
        public ulong Capacity;
    }
}
