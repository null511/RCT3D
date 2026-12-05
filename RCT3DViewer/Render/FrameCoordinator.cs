using System.Diagnostics;
using Silk.NET.Vulkan;
using Silk.NET.Windowing;

namespace RCT3D.Render;

internal sealed unsafe class FrameCoordinator(IWindow window, VulkanRenderResources resources)
{
    private bool framebufferResized;
    private uint _currentFrame;
    private readonly int[] timestampGenerations = new int[VulkanRenderResources.MaxFramesInFlight];

    public double ActiveFrameTimeMilliseconds { get; private set; }
    public FramePerformanceStatistics PerformanceStatistics { get; } = new();
    //public uint CurrentFrame => _currentFrame;


    public void RenderFrame(
        double deltaTime,
        Action<double> prepareFrame,
        Action<CommandBuffer, uint, uint> recordFrame,
        Action frameSubmitted,
        Action<bool> swapchainRecreated,
        Action<CommandBuffer, uint>? drawPresentation = null)
    {
        resources.EnsureInitialized();
        if (window.FramebufferSize.X == 0 || window.FramebufferSize.Y == 0) {
            PerformanceStatistics.Reset();
            return;
        }
        if (framebufferResized && !RecreateSwapchain(swapchainRecreated)) return;

        var frameStart = Stopwatch.GetTimestamp();
        long synchronizationTicks = 0;
        long fenceTicks = 0;
        uint imageIndex = 0;
        var synchronizationStart = Stopwatch.GetTimestamp();
        resources.Vk!.WaitForFences(resources.LogicalDevice, 1, in resources.InFlightFences[_currentFrame], true, ulong.MaxValue);
        fenceTicks = Stopwatch.GetTimestamp() - synchronizationStart;
        synchronizationTicks += fenceTicks;
        var timestamps = PerformanceStatistics.Enabled ? resources.EnsureGpuTimestamps() : resources.GpuTimestamps;
        var fence = resources.InFlightFences[_currentFrame];
        if (timestamps is not null && PerformanceStatistics.Enabled && timestampGenerations[_currentFrame] == PerformanceStatistics.Generation) {
            var status = timestamps.ReadAfterFrameFence(_currentFrame, fence, out var gpuMilliseconds);
            PerformanceStatistics.GpuStatus = status switch {
                GpuTimestampReadStatus.Available => "available",
                GpuTimestampReadStatus.Unsupported => "timestamps unsupported by graphics queue",
                _ => "sample unavailable"
            };
            if (status == GpuTimestampReadStatus.Available)
                PerformanceStatistics.Set(FramePerformanceMetric.GpuFrame, gpuMilliseconds);
            else
                timestamps.InvalidateAfterFrameFence(_currentFrame, fence);
        }
        else if (timestamps is not null) {
            timestamps.InvalidateAfterFrameFence(_currentFrame, fence);
            if (PerformanceStatistics.Enabled && timestamps.Status != GpuTimestampReadStatus.Available)
                PerformanceStatistics.GpuStatus = timestamps.Status == GpuTimestampReadStatus.Unsupported
                    ? "timestamps unsupported by graphics queue" : "timestamp query pool unavailable";
        }
        synchronizationStart = Stopwatch.GetTimestamp();

        var acquireResult = resources.DeviceContext!.SwapchainExtension!.AcquireNextImage(
            resources.LogicalDevice, resources.Swapchain, ulong.MaxValue,
            resources.ImageAvailableSemaphores[_currentFrame], default, ref imageIndex);

        var acquireTicks = Stopwatch.GetTimestamp() - synchronizationStart;
        synchronizationTicks += acquireTicks;

        if (acquireResult == Result.ErrorOutOfDateKhr) {
            PerformanceStatistics.Reset();
            RecreateSwapchain(swapchainRecreated);
            return;
        }

        if (acquireResult != Result.Success && acquireResult != Result.SuboptimalKhr)
            throw new Exception($"Failed to acquire a swapchain image: {acquireResult}.");

        var recreateAfterPresent = acquireResult == Result.SuboptimalKhr;
        if (resources.ImagesInFlight[imageIndex].Handle != 0) {
            synchronizationStart = Stopwatch.GetTimestamp();
            resources.Vk.WaitForFences(resources.LogicalDevice, 1, in resources.ImagesInFlight[imageIndex], true, ulong.MaxValue);
            var imageFenceTicks = Stopwatch.GetTimestamp() - synchronizationStart;
            synchronizationTicks += imageFenceTicks;
            fenceTicks += imageFenceTicks;
        }

        resources.ImagesInFlight[imageIndex] = resources.InFlightFences[_currentFrame];
        var commandBuffer = resources.CommandBuffers[imageIndex];
        var phaseStart = PerformanceStatistics.Enabled ? Stopwatch.GetTimestamp() : 0;
        resources.ImGuiRenderer?.BeginFrame((int)resources.SwapchainExtent.Width, (int)resources.SwapchainExtent.Height, (float)deltaTime);
        prepareFrame(ActiveFrameTimeMilliseconds);
        if (PerformanceStatistics.Enabled)
            PerformanceStatistics.Set(FramePerformanceMetric.UiPreparation, Stopwatch.GetElapsedTime(phaseStart).TotalMilliseconds);
        phaseStart = PerformanceStatistics.Enabled ? Stopwatch.GetTimestamp() : 0;
        resources.BeginCommands(commandBuffer);
        if (PerformanceStatistics.Enabled)
            timestamps!.BeginFrame(commandBuffer, _currentFrame, fence);
        recordFrame(commandBuffer, imageIndex, _currentFrame);
        resources.EndCommands(commandBuffer, imageIndex,
            drawPresentation is null ? null : buffer => drawPresentation(buffer, _currentFrame),
            PerformanceStatistics.Enabled ? _currentFrame : null);
        if (PerformanceStatistics.Enabled)
            PerformanceStatistics.Set(FramePerformanceMetric.CommandRecording, Stopwatch.GetElapsedTime(phaseStart).TotalMilliseconds);

        var waitStages = PipelineStageFlags.AllCommandsBit;
        var imageAvailableSemaphore = resources.ImageAvailableSemaphores[_currentFrame];
        var renderFinishedSemaphore = resources.RenderFinishedSemaphores[imageIndex];

        SubmitInfo submitInfo = new() {
            SType = StructureType.SubmitInfo,
            WaitSemaphoreCount = 1,
            PWaitSemaphores = &imageAvailableSemaphore,
            PWaitDstStageMask = &waitStages,
            CommandBufferCount = 1,
            PCommandBuffers = &commandBuffer,
            SignalSemaphoreCount = 1,
            PSignalSemaphores = &renderFinishedSemaphore
        };

        phaseStart = PerformanceStatistics.Enabled ? Stopwatch.GetTimestamp() : 0;
        resources.Vk.ResetFences(resources.LogicalDevice, 1, in resources.InFlightFences[_currentFrame]);
        var submitResult = resources.Vk.QueueSubmit(resources.GraphicsQueue, 1, in submitInfo, resources.InFlightFences[_currentFrame]);
        if (submitResult != Result.Success)
            throw new Exception($"Failed to submit the frame to the graphics queue: {submitResult}.");
        if (PerformanceStatistics.Enabled)
            timestampGenerations[_currentFrame] = PerformanceStatistics.Generation;

        frameSubmitted();
        if (PerformanceStatistics.Enabled)
            PerformanceStatistics.Set(FramePerformanceMetric.Submission, Stopwatch.GetElapsedTime(phaseStart).TotalMilliseconds);

        var swapchain = resources.Swapchain;

        PresentInfoKHR presentInfo = new() {
            SType = StructureType.PresentInfoKhr,
            WaitSemaphoreCount = 1,
            PWaitSemaphores = &renderFinishedSemaphore,
            SwapchainCount = 1,
            PSwapchains = &swapchain,
            PImageIndices = &imageIndex
        };

        synchronizationStart = Stopwatch.GetTimestamp();
        var presentResult = resources.DeviceContext.SwapchainExtension.QueuePresent(resources.GraphicsQueue, in presentInfo);
        var presentTicks = Stopwatch.GetTimestamp() - synchronizationStart;
        synchronizationTicks += presentTicks;
        if (presentResult != Result.Success && presentResult != Result.SuboptimalKhr && presentResult != Result.ErrorOutOfDateKhr)
            throw new Exception($"Failed to present a swapchain image: {presentResult}.");

        ActiveFrameTimeMilliseconds = Math.Max(
            0.0,
            Stopwatch.GetElapsedTime(frameStart).TotalMilliseconds - synchronizationTicks * 1000.0 / Stopwatch.Frequency);
        if (PerformanceStatistics.Enabled) {
            PerformanceStatistics.Set(FramePerformanceMetric.CpuActive, ActiveFrameTimeMilliseconds);
            PerformanceStatistics.Set(FramePerformanceMetric.FenceWait, fenceTicks * 1000.0 / Stopwatch.Frequency);
            PerformanceStatistics.Set(FramePerformanceMetric.ImageAcquire, acquireTicks * 1000.0 / Stopwatch.Frequency);
            PerformanceStatistics.Set(FramePerformanceMetric.Present, presentTicks * 1000.0 / Stopwatch.Frequency);
            PerformanceStatistics.CompleteFrame(deltaTime);
        }

        _currentFrame = (_currentFrame + 1) % VulkanRenderResources.MaxFramesInFlight;
        if (recreateAfterPresent || framebufferResized || presentResult == Result.SuboptimalKhr || presentResult == Result.ErrorOutOfDateKhr)
            RecreateSwapchain(swapchainRecreated);
    }

    public void MarkFramebufferResized()
    {
        framebufferResized = true;
    }

    private bool RecreateSwapchain(Action<bool> swapchainRecreated)
    {
        var framebufferSize = window.FramebufferSize;
        if (framebufferSize.X == 0 || framebufferSize.Y == 0) return false;

        var previousExtent = resources.SwapchainExtent;
        resources.RecreateSwapchain();
        PerformanceStatistics.Reset();

        var extent = resources.SwapchainExtent;
        swapchainRecreated(previousExtent.Width != extent.Width || previousExtent.Height != extent.Height);
        _currentFrame = 0;
        framebufferResized = false;

        return true;
    }
}
