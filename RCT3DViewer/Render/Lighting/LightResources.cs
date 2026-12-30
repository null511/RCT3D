using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace RCT3D.Render.Lighting;

internal sealed unsafe class LightResources : IDisposable
{
    public const uint BindingCount = 7;
    private const ulong MaxFrameBytes = 128 * 1024 * 1024;
    private readonly VulkanDeviceContext context;
    private readonly FrameResources[] frames = Enumerable.Range(0, VulkanRenderResources.MaxFramesInFlight)
        .Select(_ => new FrameResources()).ToArray();
    private PointLight[] staticLights = [];
    private LightData staticData = LightGrid.Build([], null, 8, true);
    private LightData? emptyDynamicData;
    private int revision;
    private bool dynamicOverflowReported;
    private DescriptorSetLayout layout;
    private DescriptorPool pool;

    public DescriptorSet GetDescriptorSet(uint currentFrame) => frames[currentFrame].Set;


    public LightResources(VulkanDeviceContext context)
    {
        this.context = context;

        try {
            layout = CreateLayout(context);

            var poolSize = new DescriptorPoolSize {
                Type = DescriptorType.StorageBuffer,
                DescriptorCount = BindingCount * (uint)frames.Length,
            };
            var poolInfo = new DescriptorPoolCreateInfo {
                SType = StructureType.DescriptorPoolCreateInfo,
                MaxSets = (uint)frames.Length,
                PoolSizeCount = 1,
                PPoolSizes = &poolSize,
            };
            Check(context.Api.CreateDescriptorPool(context.LogicalDevice, in poolInfo, null, out pool));

            var descriptorLayout = layout;
            var allocate = new DescriptorSetAllocateInfo {
                SType = StructureType.DescriptorSetAllocateInfo,
                DescriptorPool = pool,
                DescriptorSetCount = 1,
                PSetLayouts = &descriptorLayout,
            };
            for (uint i = 0; i < frames.Length; i++) {
                Check(context.Api.AllocateDescriptorSets(context.LogicalDevice, in allocate, out frames[i].Set));
                Update([], i);
            }
        }
        catch {
            Dispose();
            throw;
        }
    }

    public static DescriptorSetLayout CreateLayout(VulkanDeviceContext context)
    {
        var bindings = stackalloc DescriptorSetLayoutBinding[(int)BindingCount];
        for (uint i = 0; i < BindingCount; i++) {
            bindings[i] = new DescriptorSetLayoutBinding {
                Binding = i,
                DescriptorCount = 1,
                DescriptorType = DescriptorType.StorageBuffer,
                StageFlags = ShaderStageFlags.ComputeBit | ShaderStageFlags.FragmentBit,
            };
        }

        var info = new DescriptorSetLayoutCreateInfo {
            SType = StructureType.DescriptorSetLayoutCreateInfo,
            BindingCount = BindingCount,
            PBindings = bindings,
        };

        Check(context.Api.CreateDescriptorSetLayout(context.LogicalDevice, in info, null, out var result));
        return result;
    }

    public void Upload(LightData data)
    {
        staticData = data;
        staticLights = data.Lights.Select(light => new PointLight(light.Position, light.Color, light.Range)).ToArray();
        revision++;
        dynamicOverflowReported = false;
    }

    // The caller has waited for this frame slot's fence before touching its descriptors or mapped memory.
    public void Update(IReadOnlyList<PointLight> lights, uint currentFrame)
    {
        var parameters = LightGrid.Expand(staticData.Parameters, lights);
        if (parameters != staticData.Parameters) {
            staticData = LightGrid.Build(staticLights, parameters, 8, false);
            revision++;
        }
        LightData dynamicData;
        if (lights.Count == 0) {
            if (emptyDynamicData is null || emptyDynamicData.Parameters != parameters)
                emptyDynamicData = LightGrid.Build([], parameters, 4, false);
            dynamicData = emptyDynamicData;
        }
        else {
            dynamicData = LightGrid.Build(lights, parameters, 4, !dynamicOverflowReported);
            dynamicOverflowReported |= dynamicData.Overflowed;
        }
        var frame = frames[currentFrame];
        ReadOnlySpan<ulong> sizes = [
            (ulong)sizeof(LightGridParameters),
            Math.Max((ulong)sizeof(LightBin), (ulong)staticData.Bins.Length * (ulong)sizeof(LightBin)),
            Math.Max((ulong)sizeof(GpuLight), (ulong)staticData.Lights.Length * (ulong)sizeof(GpuLight)),
            Math.Max(sizeof(uint), (ulong)staticData.Indices.Length * sizeof(uint)),
            Math.Max((ulong)sizeof(LightBin), (ulong)dynamicData.Bins.Length * (ulong)sizeof(LightBin)),
            Math.Max((ulong)sizeof(GpuLight), (ulong)dynamicData.Lights.Length * (ulong)sizeof(GpuLight)),
            Math.Max(sizeof(uint), (ulong)dynamicData.Indices.Length * sizeof(uint)),
        ];
        EnsureCapacity(frame, sizes);
        var mapped = (byte*)frame.Mapped;
        var staticChanged = frame.Revision != revision;
        if (staticChanged) {
            *(LightGridParameters*)(mapped + frame.Offsets[0]) = parameters;
            staticData.Bins.AsSpan().CopyTo(new Span<LightBin>(mapped + frame.Offsets[1], staticData.Bins.Length));
            staticData.Lights.AsSpan().CopyTo(new Span<GpuLight>(mapped + frame.Offsets[2], staticData.Lights.Length));
            staticData.Indices.AsSpan().CopyTo(new Span<uint>(mapped + frame.Offsets[3], staticData.Indices.Length));
            frame.Revision = revision;
        }
        if (staticChanged || lights.Count != 0 || frame.DynamicLightCount != 0) {
            dynamicData.Bins.AsSpan().CopyTo(new Span<LightBin>(mapped + frame.Offsets[4], dynamicData.Bins.Length));
            dynamicData.Lights.AsSpan().CopyTo(new Span<GpuLight>(mapped + frame.Offsets[5], dynamicData.Lights.Length));
            dynamicData.Indices.AsSpan().CopyTo(new Span<uint>(mapped + frame.Offsets[6], dynamicData.Indices.Length));
        }
        frame.DynamicLightCount = lights.Count;
    }

    private void EnsureCapacity(FrameResources frame, ReadOnlySpan<ulong> sizes)
    {
        var fits = frame.Buffer.Handle != 0;
        for (var i = 0; i < sizes.Length; i++) fits &= sizes[i] <= frame.Capacities[i];
        if (fits) return;

        var vk = context.Api;
        var device = context.LogicalDevice;
        vk.GetPhysicalDeviceProperties(context.PhysicalDevice, out var properties);
        var alignment = Math.Max(1UL, properties.Limits.MinStorageBufferOffsetAlignment);
        var capacities = new ulong[BindingCount];
        var offsets = new ulong[BindingCount];
        ulong size = 0;
        for (var i = 0; i < sizes.Length; i++) {
            var capacity = sizes[i] <= frame.Capacities[i] ? frame.Capacities[i]
                : Math.Max(sizes[i], Math.Min(frame.Capacities[i] * 2, properties.Limits.MaxStorageBufferRange));
            if (capacity > properties.Limits.MaxStorageBufferRange)
                throw new InvalidOperationException($"Point light buffer range {capacity} exceeds the Vulkan limit.");
            capacities[i] = capacity;
            offsets[i] = checked((size + alignment - 1) / alignment * alignment);
            size = checked(offsets[i] + capacity);
        }
        if (size > MaxFrameBytes)
            throw new InvalidOperationException("Combined point light buffers exceed 128 MiB per frame slot (256 MiB for two slots).");

        Buffer next = default;
        DeviceMemory nextMemory = default;
        void* mapped = null;
        try {
            var info = new BufferCreateInfo {
                SType = StructureType.BufferCreateInfo, Size = size,
                Usage = BufferUsageFlags.StorageBufferBit, SharingMode = SharingMode.Exclusive,
            };
            Check(vk.CreateBuffer(device, in info, null, out next));
            vk.GetBufferMemoryRequirements(device, next, out var requirements);
            var allocate = new MemoryAllocateInfo {
                SType = StructureType.MemoryAllocateInfo, AllocationSize = requirements.Size,
                MemoryTypeIndex = context.FindMemoryType(requirements.MemoryTypeBits,
                    MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit),
            };
            Check(vk.AllocateMemory(device, in allocate, null, out nextMemory));
            Check(vk.BindBufferMemory(device, next, nextMemory, 0));
            Check(vk.MapMemory(device, nextMemory, 0, size, 0, &mapped));
            new Span<byte>(mapped, checked((int)size)).Clear();
        }
        catch {
            if (mapped != null) vk.UnmapMemory(device, nextMemory);
            if (next.Handle != 0) vk.DestroyBuffer(device, next, null);
            if (nextMemory.Handle != 0) vk.FreeMemory(device, nextMemory, null);
            throw;
        }

        var descriptors = stackalloc DescriptorBufferInfo[(int)BindingCount];
        var writes = stackalloc WriteDescriptorSet[(int)BindingCount];
        for (uint i = 0; i < BindingCount; i++) {
            descriptors[i] = new DescriptorBufferInfo { Buffer = next, Offset = offsets[i], Range = capacities[i] };
            writes[i] = new WriteDescriptorSet {
                SType = StructureType.WriteDescriptorSet, DstSet = frame.Set, DstBinding = i,
                DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &descriptors[i],
            };
        }
        vk.UpdateDescriptorSets(device, BindingCount, writes, 0, null);
        ReleaseFrame(frame);
        frame.Buffer = next;
        frame.Memory = nextMemory;
        frame.Mapped = mapped;
        frame.Capacities = capacities;
        frame.Offsets = offsets;
        frame.Revision = -1;
    }

    private void ReleaseFrame(FrameResources frame)
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        if (frame.Mapped != null) vk.UnmapMemory(device, frame.Memory);
        if (frame.Buffer.Handle != 0) vk.DestroyBuffer(device, frame.Buffer, null);
        if (frame.Memory.Handle != 0) vk.FreeMemory(device, frame.Memory, null);
        frame.Mapped = null;
        frame.Buffer = default;
        frame.Memory = default;
    }

    private static void Check(Result result)
    {
        if (result != Result.Success) throw new InvalidOperationException($"Point light Vulkan resource operation failed: {result}.");
    }

    public void Dispose()
    {
        var vk = context.Api;
        var device = context.LogicalDevice;

        if (pool.Handle != 0) vk.DestroyDescriptorPool(device, pool, null);
        foreach (var frame in frames) ReleaseFrame(frame);
        if (layout.Handle != 0) vk.DestroyDescriptorSetLayout(device, layout, null);
        pool = default;
        layout = default;
    }

    private sealed class FrameResources
    {
        public DescriptorSet Set;
        public Buffer Buffer;
        public DeviceMemory Memory;
        public void* Mapped;
        public ulong[] Capacities = new ulong[BindingCount];
        public ulong[] Offsets = new ulong[BindingCount];
        public int Revision = -1;
        public int DynamicLightCount;
    }
}
