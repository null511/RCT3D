using RCT3D.Audio;
using RCT3D.Camera;
using RCT3D.Configuration;
using RCT3D.Render.UI;
using Silk.NET.Input;
using Silk.NET.Vulkan;

namespace RCT3D.Render.Park;

internal sealed class ParkScreen : IViewerScreen
{
    private readonly GraphicsOptionsStore graphicsOptionsStore;
    private readonly ParkRenderResources resources;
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
        GraphicsOptionsStore graphicsOptionsStore,
        VulkanRenderResources shared,
        ViewerUiController ui,
        ParkStartupData startup)
    {
        this.graphicsOptionsStore = graphicsOptionsStore;
        this.ui = ui;

        camera = new CameraManager { FieldOfViewDegrees = startup.GraphicsOptions.FieldOfView };
        resources = new ParkRenderResources(shared, startup.TerrainMaterials, startup.PathMaterials,
            startup.PathAccessoryAssets, startup.TreeSceneryAssets, startup.GraphicsOptions);

        try {
            frameRenderer = new FrameRenderer(resources, ui, camera);
            scene = new ParkSceneController(startup.Simulation, resources, ui, camera, frameRenderer);
            peepMode = new PeepModeController(camera, scene);
            audio = new ParkAudioController(startup.Simulation, ui);
        }
        catch {
            resources.Dispose();
            throw;
        }
    }

    public void Load(string parkPath, float terrainSkirtFloor) => scene.LoadPark(parkPath, terrainSkirtFloor);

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
            var resolution = resources.DeferredTargets!.ShadowTargets!.Resolution;
            resources.ApplyShadowSettings(settings.Resolution, settings.Radius);

            if (resolution != settings.Resolution)
                frameRenderer.InvalidateShadowMap();
        }

        scene.Update();

        if (scene.Simulation.SimulationFailure is { } failure)
            throw new InvalidOperationException("The OpenRCT2 simulation failed.", failure);

        if (IsReady)
            peepMode.UpdateRideCamera(ui.LookAheadDistance);
        audio.Update(camera, scene);
    }

    public void PrepareFrame(double deltaTime, double activeFrameTimeMilliseconds)
    {
        var tileX = (int)MathF.Floor(camera.Position.X / WorldUnits.TileSize);
        var tileY = (int)MathF.Floor(camera.Position.Z / WorldUnits.TileSize);
        var sections = frameRenderer.SectionMetrics;
        ui.RendererProfile = frameRenderer.Profile;
        ui.RestoreProfilerView = IsReady ? RestoreProfilerView : null;
        var extent = resources.SwapchainExtent;
        ui.ProfilerContext = new ProfilerCaptureContext(
            ui.LoadedParkName, extent.Width, extent.Height, resources.SharedResources.SwapchainResources!.PresentMode.ToString(),
            camera.Position, camera.Mode.ToString(), camera.CaptureView(), camera.FieldOfViewDegrees, scene.IsPaused, ui.TaaEnabled, ui.WireframeEnabled,
            ui.ShadowMappingEnabled, ui.ShadowResolution, ui.ShadowRadius,
            ui.RidesRenderDistance, ui.SupportsRenderDistance, ui.SceneryRenderDistance);

        ui.BuildFrameUi(deltaTime, activeFrameTimeMilliseconds, scene.GameTimeOfDayHours, scene.IsPaused, scene.ParkStatus, uiSprites,
            tileX, tileY, sections.Visible, sections.Total, frameRenderer.CameraVisibilityMetrics,
            frameRenderer.ShadowVisibilityMetrics, scene.GetTrackElementsAtTile(tileX, tileY),
            scene.TogglePause, camera.Mode, peepMode.SelectCameraMode, peepMode.IsEnabled, peepMode.StatusMessage,
            peepMode.Toggle, QueueShadowSettings, ApplyFieldOfView, graphicsOptionsStore.Save, resources.DeviceContext!.SupportsWireframe);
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
            scene.WaterMesh, scene.TrackMesh, scene.RideSupportMesh, scene.RideEntranceExitMesh,
            scene.RenderRegions, scene.UpdateVehicleInstances);

    public void DrawPresentation(CommandBuffer commandBuffer, uint currentFrame) =>
        frameRenderer.DrawPresentation(commandBuffer, currentFrame);

    public void FrameSubmitted()
    {
        scene.FrameSubmitted();
        frameRenderer.FrameSubmitted();
    }

    public void Resize(bool extentChanged)
    {
        resources.RecreateSwapchain();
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
            input?.Dispose();
            input = null;

            try {
                audio.Dispose();
            }
            finally {
                try {
                    scene.Dispose();
                }
                finally {
                    resources.Dispose();
                }
            }
        }
    }
}
