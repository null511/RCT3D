using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace RCT3D.Render.StaticLighting;

internal sealed unsafe class StaticLightResources : IDisposable
{
    private readonly VulkanDeviceContext context;
    private DescriptorSetLayout layout;
    private DescriptorPool pool;
    private DescriptorSet set;
    private Buffer buffer;
    private DeviceMemory memory;

    public DescriptorSet DescriptorSet => set;

    public StaticLightResources(VulkanDeviceContext context)
    {
        this.context = context;
        try {
            layout = CreateLayout(context);
            var size = new DescriptorPoolSize { Type = DescriptorType.StorageBuffer, DescriptorCount = 4 };
            var info = new DescriptorPoolCreateInfo {
                SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 1, PPoolSizes = &size
            };
            Check(context.Api.CreateDescriptorPool(context.LogicalDevice, in info, null, out pool));
            var descriptorLayout = layout;
            var allocate = new DescriptorSetAllocateInfo {
                SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = pool,
                DescriptorSetCount = 1, PSetLayouts = &descriptorLayout
            };
            Check(context.Api.AllocateDescriptorSets(context.LogicalDevice, in allocate, out set));
            Upload(StaticLightGrid.Build([]));
        }
        catch {
            Dispose();
            throw;
        }
    }

    public static DescriptorSetLayout CreateLayout(VulkanDeviceContext context)
    {
        var bindings = stackalloc DescriptorSetLayoutBinding[4];
        for (uint i = 0; i < 4; i++) {
            bindings[i] = new DescriptorSetLayoutBinding {
                Binding = i, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer,
                StageFlags = ShaderStageFlags.ComputeBit | ShaderStageFlags.FragmentBit
            };
        }
        var info = new DescriptorSetLayoutCreateInfo {
            SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 4, PBindings = bindings
        };
        Check(context.Api.CreateDescriptorSetLayout(context.LogicalDevice, in info, null, out var result));
        return result;
    }

    public void Upload(StaticLightData data)
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        vk.GetPhysicalDeviceProperties(context.PhysicalDevice, out var properties);
        var alignment = Math.Max(1UL, properties.Limits.MinStorageBufferOffsetAlignment);
        var sizes = stackalloc ulong[4] {
            (ulong)sizeof(StaticLightGridParameters),
            Math.Max((ulong)sizeof(StaticLightBin), checked((ulong)data.Bins.Length * (ulong)sizeof(StaticLightBin))),
            Math.Max((ulong)sizeof(StaticGpuLight), checked((ulong)data.Lights.Length * (ulong)sizeof(StaticGpuLight))),
            Math.Max((ulong)sizeof(uint), checked((ulong)data.Indices.Length * sizeof(uint)))
        };
        var offsets = stackalloc ulong[4];
        ulong size = 0;
        for (var i = 0; i < 4; i++) {
            if (sizes[i] > properties.Limits.MaxStorageBufferRange)
                throw new InvalidOperationException($"Static light buffer range {sizes[i]} exceeds the Vulkan limit.");
            offsets[i] = checked((size + alignment - 1) / alignment * alignment);
            size = checked(offsets[i] + sizes[i]);
        }
        Buffer next = default;
        DeviceMemory nextMemory = default;
        try {
            var info = new BufferCreateInfo {
                SType = StructureType.BufferCreateInfo, Size = size,
                Usage = BufferUsageFlags.StorageBufferBit, SharingMode = SharingMode.Exclusive
            };
            Check(vk.CreateBuffer(device, in info, null, out next));
            vk.GetBufferMemoryRequirements(device, next, out var requirements);
            var allocate = new MemoryAllocateInfo {
                SType = StructureType.MemoryAllocateInfo, AllocationSize = requirements.Size,
                MemoryTypeIndex = context.FindMemoryType(requirements.MemoryTypeBits,
                    MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit)
            };
            Check(vk.AllocateMemory(device, in allocate, null, out nextMemory));
            Check(vk.BindBufferMemory(device, next, nextMemory, 0));
            void* mapped;
            Check(vk.MapMemory(device, nextMemory, 0, size, 0, &mapped));
            *(StaticLightGridParameters*)((byte*)mapped + offsets[0]) = data.Parameters;
            data.Bins.AsSpan().CopyTo(new Span<StaticLightBin>((byte*)mapped + offsets[1], data.Bins.Length));
            data.Lights.AsSpan().CopyTo(new Span<StaticGpuLight>((byte*)mapped + offsets[2], data.Lights.Length));
            data.Indices.AsSpan().CopyTo(new Span<uint>((byte*)mapped + offsets[3], data.Indices.Length));
            vk.UnmapMemory(device, nextMemory);
            var descriptors = stackalloc DescriptorBufferInfo[4];
            var writes = stackalloc WriteDescriptorSet[4];
            for (uint i = 0; i < 4; i++) {
                descriptors[i] = new DescriptorBufferInfo { Buffer = next, Offset = offsets[i], Range = sizes[i] };
                writes[i] = new WriteDescriptorSet {
                    SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = i,
                    DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &descriptors[i]
                };
            }
            vk.UpdateDescriptorSets(device, 4, writes, 0, null);
            if (buffer.Handle != 0) vk.DestroyBuffer(device, buffer, null);
            if (memory.Handle != 0) vk.FreeMemory(device, memory, null);
            buffer = next;
            memory = nextMemory;
        }
        catch {
            if (next.Handle != 0) vk.DestroyBuffer(device, next, null);
            if (nextMemory.Handle != 0) vk.FreeMemory(device, nextMemory, null);
            throw;
        }
    }

    private static void Check(Result result)
    {
        if (result != Result.Success) throw new InvalidOperationException($"Static light Vulkan resource operation failed: {result}.");
    }

    public void Dispose()
    {
        var vk = context.Api;
        var device = context.LogicalDevice;
        if (pool.Handle != 0) vk.DestroyDescriptorPool(device, pool, null);
        if (buffer.Handle != 0) vk.DestroyBuffer(device, buffer, null);
        if (memory.Handle != 0) vk.FreeMemory(device, memory, null);
        if (layout.Handle != 0) vk.DestroyDescriptorSetLayout(device, layout, null);
        pool = default; buffer = default; memory = default; layout = default;
    }
}
