using ImGuiNET;
using Microsoft.Extensions.Logging;
using NativeFileDialogSharp;
using RCT3D.Camera;
using RCT3D.Configuration;
using RCT3D.Interop.Models;
using RCT3D.Loading;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Simulation;
using System.Numerics;

namespace RCT3D.Render.UI;

internal sealed class ViewerUiController(
    ILogger<ViewerUiController> logger,
    ViewerSettingsUiController settings,
    ProfilerUiController profiler,
    ViewerCommandQueue commands)
{
    private const float WeatherSmoothingTimeSeconds = 1.0f;
    private const float WetnessRiseTimeSeconds = 3.0f;
    private const float WetnessDecayTimeSeconds = 15.0f;
    private const double WindCycleSeconds = 120.0;

    private readonly ILogger logger = logger;

    private string? _loadedParkPath;
    private string? _parkLoadError;
    private string? _loadingParkPath;
    private ParkLoadProgress? _parkLoadProgress;
    private bool _isParkLoading;
    private bool _showTimeAndWeatherPanel;
    private bool _showDebugPanel;
    private bool _showDebug;
    private bool _debugTrackPaths;
    private bool _rideViewpoints;
    private bool _showPeeps = true;
    private bool _showParkLoadError;
    private string? _uiSpriteError;
    private bool _showUiSpriteError;
    private bool _useGameTime;
    private bool _useGameWeather = true;
    private float _timeOfDayHours = 8.4f;
    private float _azimuthDegrees = 60.0f;
    private float _zenithDegrees = 14.0f;
    private float _manualPrecipitation;
    private float _smoothedPrecipitation;
    private float _smoothedWetness;
    private float _surfaceSnow;
    private float _smoothedSnowFraction;
    private int _manualWeatherKind;
    private float _windDirectionDegrees = 132.0f;
    private float _windStrength = 0.33f;
    private double _weatherAnimationSeconds;
    private double _windAnimation;
    private double _waterOffsetX;
    private double _waterOffsetZ;
    private double _waterFlowPhase;
    private float _manualGloom;
    private float? _gameTimeOfDayHours;
    private byte? _gameWeather;
    private float _displayedFps;
    private double _displayedFrameTimeMilliseconds;
    private double _fpsTextUpdateTimer = 0.5;
    private string _fpsText = string.Empty;
    private bool _wireframeEnabled;
    private int _debugView;
    private int _minimumTrackLod;

    public float AzimuthDegrees => _azimuthDegrees;
    public float ZenithDegrees => _zenithDegrees;
    public bool WireframeEnabled => _wireframeEnabled;
    public bool TaaEnabled => settings.TaaEnabled;
    public bool BloomEnabled => settings.BloomEnabled;
    public bool VolumetricEnabled => settings.VolumetricEnabled;
    public bool SsaoEnabled => settings.SsaoEnabled;
    public bool PointLightsEnabled => settings.PointLightsEnabled;
    public bool WeatherOcclusionEnabled => settings.WeatherOcclusionEnabled;
    public float BloomStrength => settings.BloomStrength;
    public bool ProfilingEnabled => profiler.ProfilingEnabled;
    public string? LoadedParkName => _loadedParkPath is null ? null : Path.GetFileName(_loadedParkPath);
    public uint DebugView => (uint)_debugView;
    public bool DebugTrackPaths => _debugTrackPaths;
    public int MinimumTrackLod => _minimumTrackLod;
    public bool RideViewpoints => _rideViewpoints;
    public bool ShowPeeps => _showPeeps;
    public float LookAheadDistance => settings.LookAheadDistance;
    public float Lod1Distance => settings.Lod1Distance;
    public float Lod2Distance => settings.Lod2Distance;
    public float Sharpening => settings.Sharpening;
    public float MipBias => settings.MipBias;
    public float RidesRenderDistance => settings.RidesRenderDistance;
    public float RideVehiclesRenderDistance => settings.RideVehiclesRenderDistance;
    public float SupportsRenderDistance => settings.SupportsRenderDistance;
    public float SceneryRenderDistance => settings.SceneryRenderDistance;
    public float PeepsRenderDistance => settings.PeepsRenderDistance;
    public bool ShadowMappingEnabled => settings.ShadowMappingEnabled;
    public float ShadowRadius => settings.ShadowRadius;
    public uint ShadowResolution => settings.ShadowResolution;
    public bool IsParkLoading => _isParkLoading;
    public GraphicsOptionsSettings AppliedGraphicsOptions => settings.AppliedGraphicsOptions;
    public bool AudioMuted => settings.AudioMuted;
    public float EffectsVolume => settings.EffectsVolume;
    public float MusicVolume => settings.MusicVolume;

    public float EffectiveTimeOfDayHours => _useGameTime && _gameTimeOfDayHours is {} gameTime
        ? gameTime : _timeOfDayHours;

    public float EffectivePrecipitation => _smoothedPrecipitation;
    public float EffectiveWetness => _smoothedWetness;
    public float SurfaceSnow => _surfaceSnow;
    public float EffectiveSnowFraction => _smoothedSnowFraction;
    public float WindDirectionDegrees => _windDirectionDegrees;
    public float WindStrength => _windStrength;
    public float WindAnimation => (float)_windAnimation;
    public Vector2 WaterOffset => new((float)_waterOffsetX, (float)_waterOffsetZ);
    public float WaterFlowPhase => (float)_waterFlowPhase;
    public Vector2 WeatherTexturePhase => new(
        (float)((_weatherAnimationSeconds * 3.2) % 1.0),
        (float)((_weatherAnimationSeconds * 0.55) % 1.0));
    public float EffectiveGloom { get; private set; }

    private float TargetPrecipitation => _useGameWeather && _gameWeather is byte weather
        ? weather switch {
            3 or 6 => 0.5f,
            4 or 5 or 7 or 8 => 1.0f,
            _ => 0.0f,
        }
        : Math.Clamp(_manualPrecipitation, 0.0f, 1.0f);

    private float TargetSnowFraction => _useGameWeather && _gameWeather is byte weather
        ? weather is >= 6 and <= 8 ? 1.0f : 0.0f
        : _manualWeatherKind == 1 ? 1.0f : 0.0f;

    public FramePerformanceStatistics? PerformanceStatistics {
        get => profiler.PerformanceStatistics;
        set => profiler.PerformanceStatistics = value;
    }

    public RendererFrameProfile? RendererProfile {
        get => profiler.RendererProfile;
        set => profiler.RendererProfile = value;
    }

    public ProfilerCaptureContext ProfilerContext {
        get => profiler.CaptureContext;
        set => profiler.CaptureContext = value;
    }

    public Action<CameraViewState>? RestoreProfilerView {
        get => profiler.RestoreView;
        set => profiler.RestoreView = value;
    }

    public void SetSsaoSupport(bool supported) => settings.SsaoSupported = supported;

    public void ToggleDebug() => _showDebugPanel = !_showDebugPanel;

    public void ShowUiSpriteError(string error)
    {
        logger.LogWarning("{UiSpriteError}", error);

        _uiSpriteError = error;
        _showUiSpriteError = true;
    }

    public void CloseScreenWindows(Action<float> applyFieldOfView)
    {
        settings.CloseScreenWindows(applyFieldOfView);
        profiler.ResetScreenWindows();

        _showDebugPanel = false;
        _showDebug = false;
        _showTimeAndWeatherPanel = false;
        _showUiSpriteError = false;
        _gameTimeOfDayHours = null;
        _gameWeather = null;
    }

    public void UnloadPark()
    {
        _loadedParkPath = null;
        _loadingParkPath = null;
        _isParkLoading = false;
        _parkLoadProgress = null;
        _surfaceSnow = 0.0f;
    }

    public void BeginParkLoad(string parkPath, ParkLoadProgress progress)
    {
        _isParkLoading = true;
        _loadingParkPath = parkPath;
        _parkLoadProgress = progress;
        _parkLoadError = null;
        _showParkLoadError = false;
    }

    public void CompleteParkLoad(string parkPath)
    {
        _loadedParkPath = parkPath;
        _loadingParkPath = null;
        _isParkLoading = false;
        _parkLoadProgress = null;
        _surfaceSnow = 0.0f;
    }

    public void ShowParkLoadError(string? message)
    {
        logger.LogError("Viewer operation failed: {Message}", message);

        _isParkLoading = false;
        _loadingParkPath = null;
        _parkLoadProgress = null;
        _parkLoadError = message;
        _showParkLoadError = true;
    }

    public void ClearParkAfterLoadFailure(string? message)
    {
        _loadedParkPath = null;
        _surfaceSnow = 0.0f;
        ShowParkLoadError(message);
    }

    public void BuildFrameUi(double deltaTime, double activeFrameMilliseconds, float? gameTimeOfDayHours, bool? isPaused, ParkStatusSnapshot? parkStatus, UiSpriteAtlas? sprites, int cameraTileX, int cameraTileY,
        int visibleSections, int totalSections,
        VisibilityQueryMetrics cameraVisibility, ReadOnlySpan<VisibilityQueryMetrics> shadowVisibility,
        IReadOnlyList<RctTrackElementData> cameraTileTrackElements, Action togglePause,
        CameraMode cameraMode, Action<CameraMode> selectCameraMode, bool peepModeEnabled, string? peepModeStatus,
        Action togglePeepMode, Action<uint, float> applyShadowSettings,
        Action<float> applyFieldOfView, bool wireframeAvailable = true)
    {
        _gameTimeOfDayHours = gameTimeOfDayHours;
        _gameWeather = parkStatus?.Status.Weather;
        var targetGloom = _useGameWeather && parkStatus is not null
            ? parkStatus.Status.WeatherGloom / 2.0f : _manualGloom;
        var elapsed = Math.Max(deltaTime, 0.0);
        _weatherAnimationSeconds = (_weatherAnimationSeconds + elapsed) % 1000000.0;
        if (isPaused == false) {
            _windAnimation = (_windAnimation + elapsed / WindCycleSeconds) % 1.0;
            var windRadians = _windDirectionDegrees * Math.PI / 180.0;
            var travel = elapsed * Math.Clamp(_windStrength, 0.0f, 1.0f) * 0.8;
            // Both water texture scales repeat over eight world units.
            _waterOffsetX = (_waterOffsetX + Math.Cos(windRadians) * travel) % 8.0;
            _waterOffsetZ = (_waterOffsetZ + Math.Sin(windRadians) * travel) % 8.0;
            _waterFlowPhase = (_waterFlowPhase + elapsed / 2.0) % 1.0;
        }
        var weatherBlend = 1.0f - MathF.Exp(-(float)elapsed / WeatherSmoothingTimeSeconds);
        var targetPrecipitation = TargetPrecipitation;
        _smoothedPrecipitation += (targetPrecipitation - _smoothedPrecipitation) * weatherBlend;
        var wetnessTime = _smoothedPrecipitation > _smoothedWetness ? WetnessRiseTimeSeconds : WetnessDecayTimeSeconds;
        var wetnessBlend = 1.0f - MathF.Exp(-(float)elapsed / wetnessTime);
        _smoothedWetness = Math.Clamp(_smoothedWetness + (_smoothedPrecipitation - _smoothedWetness) * wetnessBlend, 0.0f, 1.0f);
        if (targetPrecipitation > 0.0f) {
            var targetSnowFraction = TargetSnowFraction;
            if (_smoothedPrecipitation <= weatherBlend * targetPrecipitation)
                _smoothedSnowFraction = targetSnowFraction;
            else
                _smoothedSnowFraction += (targetSnowFraction - _smoothedSnowFraction) * weatherBlend;
        }
        var targetSurfaceSnow = targetPrecipitation > 0.0f && TargetSnowFraction > 0.0f
            ? _smoothedPrecipitation * _smoothedSnowFraction : 0.0f;
        var snowTime = targetSurfaceSnow > _surfaceSnow ? WetnessRiseTimeSeconds : WetnessDecayTimeSeconds;
        var snowBlend = 1.0f - MathF.Exp(-(float)elapsed / snowTime);
        _surfaceSnow = Math.Clamp(_surfaceSnow + (targetSurfaceSnow - _surfaceSnow) * snowBlend, 0.0f, 1.0f);
        EffectiveGloom += (Math.Clamp(targetGloom, 0.0f, 1.0f) - EffectiveGloom) * weatherBlend;

        var instantFps = deltaTime > 0.0 ? (float)(1.0 / deltaTime) : 0.0f;
        var smoothing = 1.0f - MathF.Exp(-Math.Max((float)deltaTime, 0.0f) * 5.0f);
        _displayedFps = _displayedFps <= 0.0f ? instantFps : float.Lerp(_displayedFps, instantFps, smoothing);

        if (activeFrameMilliseconds > 0.0)
            _displayedFrameTimeMilliseconds = _displayedFrameTimeMilliseconds <= 0.0
                ? activeFrameMilliseconds
                : _displayedFrameTimeMilliseconds + (activeFrameMilliseconds - _displayedFrameTimeMilliseconds) * smoothing;

        _fpsTextUpdateTimer += Math.Max(deltaTime, 0.0);
        if (_fpsTextUpdateTimer >= 0.5) {
            _fpsTextUpdateTimer %= 0.5;
            _fpsText = $"FPS: {_displayedFps:0} | CPU active: {_displayedFrameTimeMilliseconds:0.00} ms";
        }

        var viewport = ImGui.GetMainViewport();
        var toolbarMax = viewport.Pos;
        ImGui.SetNextWindowPos(viewport.Pos, ImGuiCond.Always);
        var toolbarFlags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoBackground;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var toolbarVisible = ImGui.Begin("Park toolbar", toolbarFlags);
        ImGui.PopStyleVar();
        if (toolbarVisible) {
            ImGui.BeginDisabled(!isPaused.HasValue || _isParkLoading);
            if (ParkStatusHud.ToolbarButton(sprites, "pause", isPaused == true ? "Resume" : "Pause", isPaused == true))
                togglePause();
            ImGui.EndDisabled();
            ImGui.SameLine(0, 0);
            if (ParkStatusHud.ToolbarButton(sprites, "file", "File", ImGui.IsPopupOpen("Park file menu")))
                ImGui.OpenPopup("Park file menu");
            var fileButtonMin = ImGui.GetItemRectMin();
            var fileButtonMax = ImGui.GetItemRectMax();
            ImGui.SetNextWindowPos(new Vector2(fileButtonMin.X, fileButtonMax.Y), ImGuiCond.Appearing);
            ImGui.PushStyleColor(ImGuiCol.PopupBg, new Vector4(0.16f, 0.32f, 0.48f, 0.88f));
            if (ImGui.BeginPopup("Park file menu")) {
                AnchorToolbarPopup(fileButtonMin, fileButtonMax);
                if (ImGui.MenuItem("Load Park", string.Empty, false, !_isParkLoading))
                    OpenParkPicker(commands.LoadPark);
                ImGui.Separator();
                if (ImGui.MenuItem("Quit to Menu", string.Empty, false, !_isParkLoading))
                    commands.ReturnToMenu();
                if (ImGui.MenuItem("Exit RCT3D"))
                    commands.Exit();
                ImGui.EndPopup();
            }
            ImGui.PopStyleColor();
            ImGui.SameLine(0, 10.0f);
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.17f, 0.30f, 0.13f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.22f, 0.38f, 0.17f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.13f, 0.24f, 0.10f, 1.0f));
            var viewClicked = ParkStatusHud.ToolbarButton(sprites, "view", "View", ImGui.IsPopupOpen("Park view menu"));
            ImGui.PopStyleColor(3);
            if (viewClicked)
                ImGui.OpenPopup("Park view menu");
            var viewButtonMin = ImGui.GetItemRectMin();
            var viewButtonMax = ImGui.GetItemRectMax();
            toolbarMax = viewButtonMax;
            ImGui.SetNextWindowPos(new Vector2(viewButtonMin.X, viewButtonMax.Y), ImGuiCond.Appearing);
            ImGui.PushStyleColor(ImGuiCol.PopupBg, new Vector4(0.17f, 0.30f, 0.13f, 0.88f));
            if (ImGui.BeginPopup("Park view menu")) {
                AnchorToolbarPopup(viewButtonMin, viewButtonMax);
                if (ImGui.MenuItem("Orbital Camera", string.Empty, cameraMode == CameraMode.Orbital))
                    selectCameraMode(CameraMode.Orbital);
                if (ImGui.MenuItem("Free Fly Camera", string.Empty, cameraMode == CameraMode.FreeFly))
                    selectCameraMode(CameraMode.FreeFly);
                if (ImGui.MenuItem("Peep Mode", "P", peepModeEnabled))
                    togglePeepMode();
                ImGui.Separator();
                ImGui.MenuItem("Show Peeps", string.Empty, ref _showPeeps);
                settings.DrawOptionsMenu(applyFieldOfView);
                ImGui.MenuItem("Debug Options", "F3", ref _showDebugPanel);
                ImGui.EndPopup();
            }
            ImGui.PopStyleColor();
        }
        ImGui.End();
        var (hudTop, hudBottom) = ParkStatusHud.Draw(parkStatus, _fpsText, settings.PerformanceOverlay, sprites,
            () => _showTimeAndWeatherPanel = !_showTimeAndWeatherPanel);
        if (_showTimeAndWeatherPanel && parkStatus is not null && hudBottom > hudTop) {
            var width = Math.Min(280.0f, viewport.Size.X);
            ImGui.SetNextWindowPos(new Vector2(viewport.Pos.X + viewport.Size.X, hudBottom), ImGuiCond.Always, Vector2.One);
            ImGui.SetNextWindowSize(new Vector2(width, 0.0f), ImGuiCond.Always);
            ImGui.SetNextWindowSizeConstraints(Vector2.Zero, new Vector2(width, hudBottom - hudTop));
            var flags = ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse
                | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.HorizontalScrollbar;
            if (ImGui.Begin("Time and Weather", ref _showTimeAndWeatherPanel, flags))
                DrawTimeAndWeatherControls();
            hudBottom = ImGui.GetWindowPos().Y - 5.0f;
            ImGui.End();
        }
        if (_showDebugPanel) {
            if (toolbarMax.X > viewport.Pos.X + Math.Max(0.0f, viewport.Size.X - 240.0f))
                hudTop = Math.Max(hudTop, toolbarMax.Y);
            DrawDebugPanel(hudTop, hudBottom, wireframeAvailable);
        }
        if (profiler.ProfilingEnabled)
            profiler.Draw(LoadedParkName);

        UiMessages.DrawError("UI sprite assets", ref _showUiSpriteError, _uiSpriteError ?? string.Empty);

        if (_showDebug)
            DrawDebugOverlay(cameraTileX, cameraTileY, visibleSections, totalSections, cameraVisibility, shadowVisibility,
                cameraTileTrackElements);

        if (peepModeEnabled || peepModeStatus is not null)
            DrawPeepModeOverlay(peepModeEnabled, peepModeStatus);

        DrawCommonWindows(applyShadowSettings, applyFieldOfView);
    }

    private void DrawTimeAndWeatherControls()
    {
        ImGui.SeparatorText("Time");
        ImGui.Checkbox("Use game time", ref _useGameTime);
        ImGui.BeginDisabled(_useGameTime);
        ImGui.SliderFloat("Time of day", ref _timeOfDayHours, 0.0f, 24.0f, "%.1f h");
        ImGui.EndDisabled();
        ImGui.SliderFloat("Azimuth", ref _azimuthDegrees, 0.0f, 360.0f, "%.0f°");
        ImGui.SliderFloat("Zenith", ref _zenithDegrees, 0.0f, 90.0f, "%.0f°");

        ImGui.SeparatorText("Weather");
        ImGui.Checkbox("Use game weather", ref _useGameWeather);
        ImGui.BeginDisabled(_useGameWeather);
        ImGui.SliderFloat("Precipitation", ref _manualPrecipitation, 0.0f, 1.0f, "%.2f");
        ImGui.SliderFloat("Gloom", ref _manualGloom, 0.0f, 1.0f, "%.2f");
        ImGui.EndDisabled();
        ImGui.Combo("Manual precipitation", ref _manualWeatherKind, ["Rain", "Snow"], 2);
        ImGui.SliderFloat("Wind direction", ref _windDirectionDegrees, 0.0f, 360.0f, "%.0f°");
        ImGui.SliderFloat("Wind strength", ref _windStrength, 0.0f, 1.0f, "%.2f");
    }

    public void BuildMenuUi(Action showConfiguration,
        Action<uint, float> applyShadowSettings, Action<float> applyFieldOfView)
    {
        var viewport = ImGui.GetMainViewport();

        ImGui.SetNextWindowPos(viewport.GetCenter(), ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        if (ImGui.Begin("RCT3DViewer", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse)) {
            ImGui.BeginDisabled(_isParkLoading);
            if (ImGui.Button("Load Park", new Vector2(240.0f, 0.0f)))
                OpenParkPicker(commands.LoadPark);
            if (ImGui.Button("Graphics Options", new Vector2(240.0f, 0.0f)))
                settings.OpenGraphicsOptions();
            if (ImGui.Button("Audio Options", new Vector2(240.0f, 0.0f)))
                settings.OpenAudioOptions();
            if (ImGui.Button("Configuration", new Vector2(240.0f, 0.0f)))
                showConfiguration();
            ImGui.EndDisabled();
            if (ImGui.Button("Exit", new Vector2(240.0f, 0.0f)))
                commands.Exit();
        }
        ImGui.End();

        DrawCommonWindows(applyShadowSettings, applyFieldOfView);
    }

    private void DrawCommonWindows(Action<uint, float> applyShadowSettings, Action<float> applyFieldOfView)
    {
        UiMessages.DrawError("Viewer error", ref _showParkLoadError, _parkLoadError ?? "The park could not be loaded.");

        settings.DrawWindows(applyShadowSettings, applyFieldOfView);

        if (_isParkLoading)
            DrawParkLoadingPanel();
    }

    private void DrawDebugPanel(float top, float bottom, bool wireframeAvailable)
    {
        var viewport = ImGui.GetMainViewport();
        var height = Math.Max(0.0f, bottom - top);
        if (height <= 0f || viewport.Size.X <= 0f) return;

        ImGui.SetNextWindowPos(new Vector2(viewport.Pos.X + viewport.Size.X, top), ImGuiCond.Always, new Vector2(1.0f, 0.0f));
        ImGui.SetNextWindowSize(new Vector2(Math.Min(240.0f, viewport.Size.X), height), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, new Vector2(1.0f, 1.0f));
        var flags = ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.HorizontalScrollbar;
        if (ImGui.Begin("Debug Options", ref _showDebugPanel, flags)) {
            ImGui.TextUnformatted("Debug View");
            ImGui.SetNextItemWidth(-1.0f);
            ImGui.Combo("##DebugView", ref _debugView, DebugViewOptions, DebugViewOptions.Length);
            ImGui.Checkbox("Debug overlay", ref _showDebug);
            profiler.DrawToggle();
            ImGui.BeginDisabled(!wireframeAvailable);
            ImGui.Checkbox("Wireframe", ref _wireframeEnabled);
            ImGui.EndDisabled();
            ImGui.Checkbox("Debug track paths", ref _debugTrackPaths);
            ImGui.SliderInt("Minimum LOD", ref _minimumTrackLod, 0, TrackLod.Count - 1);
            ImGui.Checkbox("Ride Viewpoints", ref _rideViewpoints);
        }
        ImGui.End();
        ImGui.PopStyleVar();
    }

    private static void DrawPeepModeOverlay(bool enabled, string? status)
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.WorkPos + new Vector2(10.0f, viewport.WorkSize.Y - 85.0f), ImGuiCond.Always, new Vector2(0.0f, 1.0f));
        ImGui.SetNextWindowBgAlpha(0.75f);

        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.AlwaysAutoResize;
        if (ImGui.Begin("Peep Mode status", flags)) {
            if (status is not null)
                UiMessages.TextWrapped(status);
            else if (enabled) {
                ImGui.TextUnformatted("Peep Mode | WASD walk | Shift run | E ride | P exit");
            }
        }
        ImGui.End();
    }

    private static void DrawDebugOverlay(int tileX, int tileY, int visibleSections, int totalSections,
        VisibilityQueryMetrics cameraVisibility, ReadOnlySpan<VisibilityQueryMetrics> shadowVisibility,
        IReadOnlyList<RctTrackElementData> trackElements)
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.WorkPos + new Vector2(10.0f, 55.0f), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.75f);

        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.AlwaysAutoResize;

        if (ImGui.Begin("Debug overlay", flags)) {
            ImGui.TextUnformatted($"Tile: {tileX}, {tileY}");
            ImGui.TextUnformatted($"Sections: {visibleSections} / {totalSections}");
            ImGui.TextUnformatted("Quadtree: parent / leaf AABB tests | planes | accepted / rejected subtrees");
            DrawVisibilityMetrics("Camera", cameraVisibility);

            for (var cascade = 0; cascade < shadowVisibility.Length; cascade++)
                DrawVisibilityMetrics($"Shadow {cascade + 1}", shadowVisibility[cascade]);

            if (trackElements.Count == 0) {
                ImGui.TextUnformatted("No ride track at this tile");
            }
            else {
                foreach (var track in trackElements) {
                    ImGui.TextUnformatted($"{track.Part} | sequence {track.Sequence}/{track.SequenceCount} | direction {track.Direction} | height {track.BaseHeight} | ride {track.RideId} ({track.RideType})");
                }
            }
        }
        ImGui.End();
    }

    private static void DrawVisibilityMetrics(string label, VisibilityQueryMetrics metrics) =>
        ImGui.TextUnformatted($"{label}: {metrics.NodeTests} / {metrics.LeafTests} | {metrics.PlaneTests} | {metrics.AcceptedSubtrees} / {metrics.RejectedSubtrees}");

    private void DrawParkLoadingPanel()
    {
        if (_parkLoadProgress is not { } progress) return;

        var snapshot = progress.Snapshot;
        var viewport = ImGui.GetMainViewport();
        var width = Math.Max(1f, Math.Min(520f, viewport.WorkSize.X * 0.9f));

        UiMessages.ConstrainWindowToViewport();
        ImGui.SetNextWindowSize(new Vector2(width, 0f), ImGuiCond.Always);
        ImGui.SetNextWindowPos(viewport.GetCenter(), ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowBgAlpha(0.94f);
        if (ImGui.Begin("Loading park", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoInputs)) {
            ImGui.TextUnformatted("Loading park");
            if (_loadingParkPath is not null) {
                ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
                UiMessages.TextWrapped(Path.GetFileName(_loadingParkPath));
                ImGui.PopStyleColor();
            }
            ImGui.Separator();
            ImGui.TextUnformatted("Overall progress");
            var overallPercent = (int)(snapshot.OverallFraction * 100f);
            ImGui.ProgressBar(snapshot.OverallFraction, new Vector2(-1f, 0f), $"{overallPercent}%");
            ImGui.TextUnformatted("Current task");
            var labelPosition = ImGui.GetCursorPos();
            UiMessages.TextWrapped(snapshot.TaskName);
            var labelHeight = Math.Max(ImGui.GetCursorPosY() - labelPosition.Y, ImGui.GetTextLineHeightWithSpacing() * 2f);
            ImGui.SetCursorPos(new Vector2(labelPosition.X, labelPosition.Y + labelHeight));
            if (snapshot.TaskFraction is { } fraction)
                ImGui.ProgressBar(fraction, new Vector2(-1f, 0f), $"{(int)(fraction * 100f)}%");
            else
                DrawIndeterminateProgressBar();
        }
        ImGui.End();
    }

    private static void DrawIndeterminateProgressBar()
    {
        var size = new Vector2(Math.Max(1f, ImGui.GetContentRegionAvail().X), ImGui.GetFrameHeight());
        var start = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##parkLoadTaskProgress", size);
        var drawList = ImGui.GetWindowDrawList();
        var rounding = ImGui.GetStyle().FrameRounding;
        drawList.AddRectFilled(start, start + size, ImGui.GetColorU32(ImGuiCol.FrameBg), rounding);
        var position = (float)(ImGui.GetTime() % 1.5 / 1.5);
        var segmentStart = Math.Max(0f, position * 1.25f - 0.25f);
        var segmentEnd = Math.Min(1f, position * 1.25f);
        drawList.AddRectFilled(start + new Vector2(segmentStart * size.X, 0f),
            start + new Vector2(segmentEnd * size.X, size.Y), ImGui.GetColorU32(ImGuiCol.PlotHistogram), rounding);
    }

    private void OpenParkPicker(Action<string> loadPark)
    {
        if (_isParkLoading) return;

        var defaultPath = _loadedParkPath is null ? string.Empty : Path.GetDirectoryName(_loadedParkPath) ?? string.Empty;

        try {
            var result = Dialog.FileOpen("park,sv4,sv6", defaultPath);

            if (result.IsError) {
                ShowParkLoadError(result.ErrorMessage);
            }
            else if (result.IsOk) {
                loadPark(result.Path);
            }
        }
        catch (Exception ex) {
            ShowParkLoadError(ex.Message);
        }
    }

    private static void AnchorToolbarPopup(Vector2 buttonMin, Vector2 buttonMax)
    {
        var viewport = ImGui.GetMainViewport();
        var size = ImGui.GetWindowSize();
        var max = viewport.Pos + viewport.Size;
        var x = Math.Clamp(buttonMin.X, viewport.Pos.X, Math.Max(viewport.Pos.X, max.X - size.X));
        var y = buttonMax.Y + size.Y <= max.Y ? buttonMax.Y : Math.Max(viewport.Pos.Y, buttonMin.Y - size.Y);
        ImGui.SetWindowPos(new Vector2(x, y));
    }


    private static readonly string[] DebugViewOptions = [
        "None",
        "Albedo",
        "Geometry Normal",
        "Texture Normal",
        "Specular Roughness",
        "Specular Metalness",
        "Specular SSS",
        "Specular Emission",
        "White-World",
        "SSAO",
        "Shadow Cascade"
    ];
}
