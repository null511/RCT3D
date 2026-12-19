using RCT3D.Audio;
using RCT3D.Camera;
using RCT3D.Loading;
using RCT3D.Render.UI;
using Silk.NET.Input;
using Silk.NET.Vulkan;
using System.Diagnostics;

namespace RCT3D.Render.Park;

internal sealed class ParkScreen : IViewerScreen
{
    private readonly ParkRenderSession renderSession;
    private readonly VulkanRenderResources shared;
    private readonly ParkRenderTargetResources targets;
    private readonly ViewerUiController ui;
    private readonly CameraManager camera;
    private readonly FrameRenderer frameRenderer;
    private readonly ParkSceneController scene;
    private readonly PeepModeController peepMode;
    private readonly ParkAudioController audio;

    private ParkInputController? input;
    private UiSpriteAtlas? uiSprites;
    private (uint Resolution, float Radius)? pendingShadows;
    private bool isDisposed;

    public bool IsReady => scene.IsReady;
    public string? LoadError => scene.LoadError;


    public ParkScreen(
        VulkanRenderResources shared,
        ViewerUiController ui,
        ParkStartupData startup,
        ParkRenderSession renderSession)
    {
        this.ui = ui;
        this.shared = shared;
        this.renderSession = renderSession;
        targets = renderSession.Targets;

        camera = new CameraManager { FieldOfViewDegrees = startup.GraphicsOptions.FieldOfView };

        frameRenderer = new FrameRenderer(shared, targets, renderSession.Geometry, renderSession.Models, ui, camera);
        startup.Simulation.PeepRenderingEnabled = ui.ShowPeeps;
        scene = new ParkSceneController(startup.Simulation, shared, targets, renderSession.Geometry, renderSession.Models, ui, camera, frameRenderer);
        peepMode = new PeepModeController(camera, scene);
        audio = new ParkAudioController(startup.Simulation, ui);
    }

    public void Load(string parkPath, float terrainSkirtFloor, ParkLoadProgress progress) =>
        scene.LoadPark(parkPath, terrainSkirtFloor, progress);

    public void AdvanceLoading()
    {
        scene.Update();
        CheckSimulationFailure();
    }

    private void CheckSimulationFailure()
    {
        if (scene.Simulation.SimulationFailure is { } failure)
            throw new InvalidOperationException("The OpenRCT2 simulation failed.", failure);
    }

    public void Activate(IInputContext inputContext, ImGuiVulkanRenderer imgui)
    {
        uiSprites = imgui.UiSprites;
        if (imgui.UiSpriteError is { } error)
            ui.ShowUiSpriteError(error);
        input = new ParkInputController(inputContext, camera, peepMode, imgui, scene.TogglePause, ui.ToggleDebug);
    }

    public void Update(double deltaTime) => input?.Update(deltaTime);

    public void ResetPerformanceProfile() => frameRenderer.Profile.Reset();

    public void BeforeRender()
    {
        if (pendingShadows is { } settings) {
            pendingShadows = null;
            var resolution = targets.DeferredTargets!.ShadowTargets!.Resolution;
            targets.ApplyShadowSettings(settings.Resolution, settings.Radius, renderSession.Models, renderSession.Geometry);

            if (resolution != settings.Resolution)
                frameRenderer.InvalidateShadowMap();
        }

        scene.Update();
        CheckSimulationFailure();

        if (IsReady)
            peepMode.UpdateRideCamera(ui.LookAheadDistance);

        var statistics = ui.PerformanceStatistics;
        var audioStart = statistics?.Enabled == true ? Stopwatch.GetTimestamp() : 0;
        audio.Update(camera, scene, statistics);
        if (audioStart != 0)
            statistics!.Set(FramePerformanceMetric.AudioHandoff, Stopwatch.GetElapsedTime(audioStart).TotalMilliseconds);
    }

    public void PrepareFrame(double deltaTime, double activeFrameTimeMilliseconds)
    {
        var tileX = (int)MathF.Floor(camera.Position.X / WorldUnits.TileSize);
        var tileY = (int)MathF.Floor(camera.Position.Z / WorldUnits.TileSize);

        var sections = frameRenderer.SectionMetrics;
        ui.RendererProfile = frameRenderer.Profile;
        ui.RestoreProfilerView = IsReady ? RestoreProfilerView : null;
        var extent = shared.SwapchainExtent;

        ui.ProfilerContext = new ProfilerCaptureContext(
            ui.LoadedParkName, extent.Width, extent.Height, shared.SwapchainResources!.PresentMode.ToString(),
            camera.Position, camera.Mode.ToString(), camera.CaptureView(), camera.FieldOfViewDegrees, scene.IsPaused, ui.TaaEnabled, ui.WireframeEnabled,
            ui.ShadowMappingEnabled, ui.ShadowResolution, ui.ShadowRadius,
            ui.RidesRenderDistance, ui.RideVehiclesRenderDistance, ui.SupportsRenderDistance, ui.SceneryRenderDistance, ui.PeepsRenderDistance, ui.ShowPeeps);

        ui.BuildFrameUi(deltaTime, activeFrameTimeMilliseconds, scene.GameTimeOfDayHours, scene.IsPaused, scene.ParkStatus, uiSprites,
            tileX, tileY, sections.Visible, sections.Total, frameRenderer.CameraVisibilityMetrics,
            frameRenderer.ShadowVisibilityMetrics, scene.GetTrackElementsAtTile(tileX, tileY),
            scene.TogglePause, camera.Mode, peepMode.SelectCameraMode, peepMode.IsEnabled, peepMode.StatusMessage,
            peepMode.Toggle, QueueShadowSettings, ApplyFieldOfView, shared.DeviceContext!.SupportsWireframe);
        scene.Simulation.PeepRenderingEnabled = ui.ShowPeeps;
    }

    private void QueueShadowSettings(uint resolution, float radius) => pendingShadows = (resolution, radius);

    private void ApplyFieldOfView(float fieldOfView) => camera.FieldOfViewDegrees = fieldOfView;

    private void RestoreProfilerView(CameraViewState view)
    {
        CameraManager.ValidateView(view);

        if (peepMode.IsEnabled || peepMode.IsEntering)
            peepMode.Exit(CameraMode.FreeFly);

        camera.RestoreView(view);
        frameRenderer.InvalidateHistory();
        ui.PerformanceStatistics?.Reset();
    }

    public void Record(CommandBuffer commandBuffer, uint imageIndex, uint currentFrame) =>
        frameRenderer.Record(commandBuffer, imageIndex, currentFrame, scene.TerrainMesh, scene.PathMesh,
            scene.WaterMesh, scene.WaterColour, scene.TrackMesh, scene.RideSupportMesh, scene.RideEntranceExitMesh,
            scene.RenderRegions, scene.UpdateVehicleInstances, scene.UpdatePeepInstances, scene.DrawPeeps, scene.DrawPeepShadows);

    public void DrawPresentation(CommandBuffer commandBuffer, uint currentFrame) =>
        frameRenderer.DrawPresentation(commandBuffer, currentFrame);

    public void FrameSubmitted()
    {
        scene.FrameSubmitted();
        frameRenderer.FrameSubmitted();
    }

    public void Resize(bool extentChanged)
    {
        targets.RecreateSwapchain(renderSession.Models);
        frameRenderer.ResetForSwapchain(extentChanged);

        if (extentChanged)
            scene.InvalidateVehicleMotionHistory();
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;

        if (ReferenceEquals(ui.RendererProfile, frameRenderer.Profile))
            ui.RendererProfile = null;

        ui.RestoreProfilerView = null;

        ui.CloseScreenWindows(ApplyFieldOfView);

        try {
            peepMode.Exit();
        }
        finally {
            try {
                Cleanup.Aggregate(o => o
                    .Run(() => input?.Dispose())
                    .Run(() => audio.Dispose())
                    .Run(() => scene.Dispose())
                    .Run(() => renderSession.Dispose()));
            }
            finally {
                input = null;
            }
        }
    }
}
