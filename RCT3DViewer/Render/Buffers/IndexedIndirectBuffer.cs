using RCT3D.Render.Shaders;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace RCT3D.Render.Buffers;

internal sealed unsafe class IndexedIndirectBuffer(VulkanDeviceContext context) : IDisposable
{
    private const int PassCount = 1 + (int)ShadowRenderTargets.CascadeCount;
    private readonly FrameBuffer[] frames = Enumerable.Range(0, VulkanRenderResources.MaxFramesInFlight * PassCount)
        .Select(_ => new FrameBuffer()).ToArray();
    private DrawIndexedIndirectCommand[] commands = [];

    public uint Draw(CommandBuffer commandBuffer, uint currentFrame, ReadOnlySpan<ParkRenderRegion> regions, int cascade = -1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(cascade, -1);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(cascade, (int)ShadowRenderTargets.CascadeCount);
        if (commands.Length < regions.Length)
            Array.Resize(ref commands, regions.Length);
        var count = 0;
        foreach (var region in regions) {
            if (region.Terrain is not { } range || !(cascade < 0 ? region.CameraVisible : region.ShadowVisible)) continue;
            commands[count++] = new DrawIndexedIndirectCommand {
                IndexCount = range.IndexCount, InstanceCount = 1, FirstIndex = range.FirstIndex,
                VertexOffset = 0, FirstInstance = 0
            };
        }
        return DrawCommands(commandBuffer, currentFrame, commands.AsSpan(0, count), cascade);
    }

    public uint DrawCommands(CommandBuffer commandBuffer, uint currentFrame, ReadOnlySpan<DrawIndexedIndirectCommand> drawCommands, int cascade = -1)
    {
        BeginPass(currentFrame, drawCommands.Length, cascade);
        return AppendAndDraw(commandBuffer, currentFrame, drawCommands, cascade);
    }

    public void BeginPass(uint currentFrame, int maxCommands, int cascade = -1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(cascade, -1);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(cascade, (int)ShadowRenderTargets.CascadeCount);
        ArgumentOutOfRangeException.ThrowIfNegative(maxCommands);

        // Reserve before recording any draws: resizing later would invalidate their buffer.
        var frame = frames[checked((int)currentFrame * PassCount + cascade + 1)];
        frame.Used = 0;
        var size = checked((ulong)maxCommands * (ulong)sizeof(DrawIndexedIndirectCommand));
        if (frame.Capacity < size) {
            var capacity = Math.Max(size, frame.Capacity * 2);
            Clear(frame);
            var info = new BufferCreateInfo {
                SType = StructureType.BufferCreateInfo,
                Size = capacity,
                Usage = BufferUsageFlags.IndirectBufferBit, SharingMode = SharingMode.Exclusive
            };
            if (context.Api.CreateBuffer(context.LogicalDevice, in info, null, out frame.Buffer) != Result.Success)
                throw new InvalidOperationException("Could not create indexed indirect buffer.");
            try {
                context.Api.GetBufferMemoryRequirements(context.LogicalDevice, frame.Buffer, out var requirements);
                var allocation = new MemoryAllocateInfo {
                    SType = StructureType.MemoryAllocateInfo, AllocationSize = requirements.Size,
                    MemoryTypeIndex = context.FindMemoryType(requirements.MemoryTypeBits,
                        MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit)
                };
                if (context.Api.AllocateMemory(context.LogicalDevice, in allocation, null, out frame.Memory) != Result.Success)
                    throw new InvalidOperationException("Could not allocate indexed indirect memory.");
                if (context.Api.BindBufferMemory(context.LogicalDevice, frame.Buffer, frame.Memory, 0) != Result.Success)
                    throw new InvalidOperationException("Could not bind indexed indirect memory.");
                void* mapped;
                if (context.Api.MapMemory(context.LogicalDevice, frame.Memory, 0, info.Size, 0, &mapped) != Result.Success)
                    throw new InvalidOperationException("Could not map indexed indirect memory.");
                frame.Mapped = mapped;
                frame.Capacity = info.Size;
            }
            catch {
                Clear(frame);
                throw;
            }
        }
    }

    public uint AppendAndDraw(CommandBuffer commandBuffer, uint currentFrame, ReadOnlySpan<DrawIndexedIndirectCommand> drawCommands, int cascade = -1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(cascade, -1);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(cascade, (int)ShadowRenderTargets.CascadeCount);
        var count = drawCommands.Length;
        if (count == 0) return 0;
        var frame = frames[checked((int)currentFrame * PassCount + cascade + 1)];
        var size = checked((ulong)count * (ulong)sizeof(DrawIndexedIndirectCommand));
        if (size > frame.Capacity - frame.Used)
            throw new InvalidOperationException("Indexed indirect pass capacity exceeded.");
        var offset = frame.Used;
        drawCommands.CopyTo(new Span<DrawIndexedIndirectCommand>((byte*)frame.Mapped + offset, count));
        frame.Used += size;
        uint calls = 0;
        for (uint first = 0; first < (uint)count;) {
            var batchCount = Math.Min((uint)count - first, context.MaxDrawIndirectCount);
            context.Api.CmdDrawIndexedIndirect(commandBuffer, frame.Buffer,
                offset + (ulong)first * (ulong)sizeof(DrawIndexedIndirectCommand), batchCount, (uint)sizeof(DrawIndexedIndirectCommand));
            first += batchCount;
            calls++;
        }
        return calls;
    }

    private void Clear(FrameBuffer frame)
    {
        if (frame.Mapped != null)
            context.Api.UnmapMemory(context.LogicalDevice, frame.Memory);
        if (frame.Buffer.Handle != 0)
            context.Api.DestroyBuffer(context.LogicalDevice, frame.Buffer, null);
        if (frame.Memory.Handle != 0)
            context.Api.FreeMemory(context.LogicalDevice, frame.Memory, null);
        frame.Mapped = null;
        frame.Buffer = default;
        frame.Memory = default;
        frame.Capacity = 0;
    }

    public void Dispose()
    {
        foreach (var frame in frames)
            Clear(frame);
    }

    private sealed class FrameBuffer
    {
        public Buffer Buffer;
        public DeviceMemory Memory;
        public void* Mapped;
        public ulong Capacity;
        public ulong Used;
    }
}
