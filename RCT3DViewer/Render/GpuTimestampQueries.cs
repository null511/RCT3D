using Silk.NET.Vulkan;

namespace RCT3D.Render;

internal enum GpuTimestampReadStatus
{
    Available,
    Unsupported,
    Unavailable
}

internal sealed unsafe class GpuTimestampQueries : IDisposable
{
    private enum FrameQueryState : byte
    {
        Idle,
        Recording,
        Pending
    }

    private readonly Vk? vk;
    private readonly Device device;
    private readonly QueryPool queryPool;
    private readonly uint frameCount;
    private readonly uint timestampValidBits;
    private readonly double timestampPeriodNanoseconds;
    private readonly FrameQueryState[] frameStates;
    private readonly GpuTimestampReadStatus initializationStatus;
    private bool isDisposed;

    public GpuTimestampReadStatus Status => isDisposed ? GpuTimestampReadStatus.Unavailable : initializationStatus;

    /// <summary>
    /// Owns one pair of timestamp queries per frame slot. Begin recording only after that slot's
    /// submission fence is signaled; submit the ended command buffer with that fence, then read or
    /// invalidate the slot only after the same fence signals. Disposal requires device-idle or
    /// otherwise completed submissions that could reference this query pool.
    /// </summary>
    public GpuTimestampQueries(VulkanDeviceContext deviceContext, uint frameCount)
    {
        ArgumentNullException.ThrowIfNull(deviceContext);
        ArgumentOutOfRangeException.ThrowIfZero(frameCount);

        this.frameCount = frameCount;
        frameStates = new FrameQueryState[frameCount];
        vk = deviceContext.Api;
        device = deviceContext.LogicalDevice;

        if (device.Handle == 0) {
            initializationStatus = GpuTimestampReadStatus.Unavailable;
            return;
        }

        uint queueFamilyCount = 0;
        vk.GetPhysicalDeviceQueueFamilyProperties(deviceContext.PhysicalDevice, ref queueFamilyCount, null);
        if (deviceContext.GraphicsQueueFamilyIndex >= queueFamilyCount)
            throw new InvalidOperationException("The selected Vulkan graphics queue family is unavailable.");

        var queueFamilies = new QueueFamilyProperties[queueFamilyCount];
        fixed (QueueFamilyProperties* queueFamiliesPtr = queueFamilies)
            vk.GetPhysicalDeviceQueueFamilyProperties(deviceContext.PhysicalDevice, ref queueFamilyCount, queueFamiliesPtr);

        timestampValidBits = queueFamilies[deviceContext.GraphicsQueueFamilyIndex].TimestampValidBits;
        vk.GetPhysicalDeviceProperties(deviceContext.PhysicalDevice, out var properties);
        timestampPeriodNanoseconds = properties.Limits.TimestampPeriod;
        if (timestampValidBits == 0 || timestampValidBits > 64 ||
            !double.IsFinite(timestampPeriodNanoseconds) || timestampPeriodNanoseconds <= 0) {
            initializationStatus = GpuTimestampReadStatus.Unsupported;
            return;
        }

        QueryPoolCreateInfo createInfo = new() {
            SType = StructureType.QueryPoolCreateInfo,
            QueryType = QueryType.Timestamp,
            QueryCount = checked(frameCount * 2),
        };

        var createResult = vk.CreateQueryPool(device, in createInfo, null, out queryPool);
        if (createResult != Result.Success)
            throw new InvalidOperationException($"Failed to create the GPU timestamp query pool: {createResult}.");

        initializationStatus = GpuTimestampReadStatus.Available;
    }

    /// <summary>
    /// Records a reset and the start timestamp. The supplied slot fence must be signaled before
    /// this call so neither the query pair nor the command buffer is still in flight.
    /// </summary>
    public void BeginFrame(CommandBuffer commandBuffer, uint frameSlot, Fence frameFence)
    {
        ValidateFrameSlot(frameSlot);
        if (Status != GpuTimestampReadStatus.Available)
            return;
        if (frameStates[frameSlot] != FrameQueryState.Idle)
            throw new InvalidOperationException("Read or invalidate the previous GPU timestamp query before reusing this frame slot.");
        if (!IsFenceSignaled(frameFence))
            throw new InvalidOperationException("The frame fence must be signaled before reusing its GPU timestamp queries.");

        var firstQuery = frameSlot * 2;
        vk!.CmdResetQueryPool(commandBuffer, queryPool, firstQuery, 2);
        vk.CmdWriteTimestamp(commandBuffer, PipelineStageFlags.TopOfPipeBit, queryPool, firstQuery);
        frameStates[frameSlot] = FrameQueryState.Recording;
    }

    public void EndFrame(CommandBuffer commandBuffer, uint frameSlot)
    {
        ValidateFrameSlot(frameSlot);
        if (Status != GpuTimestampReadStatus.Available)
            return;
        if (frameStates[frameSlot] != FrameQueryState.Recording)
            throw new InvalidOperationException("GPU timestamp recording was not started for this frame slot.");

        vk!.CmdWriteTimestamp(commandBuffer, PipelineStageFlags.BottomOfPipeBit, queryPool, frameSlot * 2 + 1);
        frameStates[frameSlot] = FrameQueryState.Pending;
    }

    /// <summary>
    /// Reads without waiting. Returns Unavailable until the submitted frame fence is signaled;
    /// pass the same fence used for that frame's queue submission.
    /// </summary>
    public GpuTimestampReadStatus ReadAfterFrameFence(uint frameSlot, Fence frameFence, out double elapsedMilliseconds)
    {
        ValidateFrameSlot(frameSlot);
        elapsedMilliseconds = 0;

        if (Status != GpuTimestampReadStatus.Available)
            return Status;
        if (frameStates[frameSlot] != FrameQueryState.Pending || !IsFenceSignaled(frameFence))
            return GpuTimestampReadStatus.Unavailable;

        ulong* results = stackalloc ulong[2];
        var firstQuery = frameSlot * 2;
        var result = vk!.GetQueryPoolResults(
            device,
            queryPool,
            firstQuery,
            2,
            (nuint)(sizeof(ulong) * 2),
            results,
            sizeof(ulong),
            QueryResultFlags.Result64Bit);

        if (result == Result.NotReady)
            return GpuTimestampReadStatus.Unavailable;
        if (result != Result.Success)
            throw new InvalidOperationException($"Failed to read GPU timestamp queries: {result}.");

        var tickDelta = GetWrappedDelta(results[0], results[1], timestampValidBits);
        elapsedMilliseconds = tickDelta * timestampPeriodNanoseconds / 1_000_000.0;
        frameStates[frameSlot] = FrameQueryState.Idle;
        return GpuTimestampReadStatus.Available;
    }

    /// <summary>Discards a completed slot's sample after its submitting fence has signaled.</summary>
    public void InvalidateAfterFrameFence(uint frameSlot, Fence frameFence)
    {
        ValidateFrameSlot(frameSlot);
        if (Status != GpuTimestampReadStatus.Available)
            return;
        if (frameStates[frameSlot] == FrameQueryState.Recording)
            throw new InvalidOperationException("Cannot invalidate GPU timestamp queries while the frame is being recorded.");
        if (frameStates[frameSlot] == FrameQueryState.Pending && !IsFenceSignaled(frameFence))
            throw new InvalidOperationException("The frame fence must be signaled before invalidating its GPU timestamp queries.");

        frameStates[frameSlot] = FrameQueryState.Idle;
    }

    /// <summary>
    /// Discards all samples after the caller has waited for device idle. Do not call while any
    /// frame is being recorded or before all submissions using this query pool have completed.
    /// </summary>
    public void InvalidateAfterDeviceIdle()
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        if (Array.Exists(frameStates, state => state == FrameQueryState.Recording))
            throw new InvalidOperationException("Cannot invalidate GPU timestamp queries while a frame is being recorded.");

        Array.Fill(frameStates, FrameQueryState.Idle);
    }

    private bool IsFenceSignaled(Fence frameFence)
    {
        if (frameFence.Handle == 0)
            throw new ArgumentException("A valid frame fence is required.", nameof(frameFence));

        var result = vk!.GetFenceStatus(device, frameFence);
        if (result == Result.Success)
            return true;
        if (result == Result.NotReady)
            return false;

        throw new InvalidOperationException($"Failed to query the frame fence status: {result}.");
    }

    private ulong GetWrappedDelta(ulong start, ulong end, uint validBits)
    {
        if (validBits == 64)
            return unchecked(end - start);

        var mask = (1UL << (int)validBits) - 1;
        return unchecked((end - start) & mask);
    }

    private void ValidateFrameSlot(uint frameSlot)
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        if (frameSlot >= frameCount)
            throw new ArgumentOutOfRangeException(nameof(frameSlot));
    }

    public void Dispose()
    {
        if (isDisposed)
            return;

        if (queryPool.Handle != 0 && vk is not null && device.Handle != 0)
            vk.DestroyQueryPool(device, queryPool, null);

        isDisposed = true;
    }
}
