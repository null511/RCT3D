using ImGuiNET;
using Microsoft.Extensions.Logging;
using NativeFileDialogSharp;
using RCT3D.Camera;
using RCT3D.Configuration;
using RCT3D.Interop.Models;
using RCT3D.Simulation;
using System.Numerics;

namespace RCT3D.Render.UI;

internal sealed class ViewerUiController
{
    private readonly ILogger logger;
    private readonly ViewerCommandQueue commands;
    private readonly AudioOptionsStore audioOptionsStore;
    private AudioOptionsSettings appliedAudioOptions = new();
    private bool showAudioOptions;
    private bool audioMuted;
    private float effectsVolume = 1.0f;
    private float musicVolume = 1.0f;
    private string? audioError;
    private bool showAudioError;

    private string? _loadedParkPath;
    private string? _parkLoadError;
    private string? _loadingParkPath;
    private string _parkLoadStatus = string.Empty;
    private bool _isParkLoading;
    private bool _showSkyModal;
    private bool _showGraphicsOptions;
    private bool _showDebugPanel;
    private bool _showDebug;
    private bool _showProfiler;
    private string? _profilerExportStatus;
    private bool _profilerExportFailed;
    private bool _debugTrackPaths;
    private bool _rideViewpoints;
    private bool _showParkLoadError;
    private string? _uiSpriteError;
    private bool _showUiSpriteError;
    private bool _useGameTime;
    private float _timeOfDayHours = 8.4f;
    private float _azimuthDegrees = 60.0f;
    private float _zenithDegrees = 14.0f;
    private float? _gameTimeOfDayHours;
    private float _displayedFps;
    private double _displayedFrameTimeMilliseconds;
    private double _fpsTextUpdateTimer = 0.5;
    private string _fpsText = string.Empty;
    private bool _wireframeEnabled;
    private bool _taaEnabled;
    private int _debugView;
    private bool _performanceOverlay;
    private float _fieldOfView;
    private float _lookAheadDistance;
    private float _sharpening;
    private float _mipBias;
    private float _ridesRenderDistance;
    private float _supportsRenderDistance;
    private float _sceneryRenderDistance;
    private bool _shadowMappingEnabled;
    private float _shadowRadius;// = ShadowRenderTargets.DefaultRadius;
    private uint _appliedShadowResolution;// = ShadowRenderTargets.DefaultResolution;
    private uint _selectedShadowResolution;// = ShadowRenderTargets.DefaultResolution;
    private string? _graphicsOptionsSaveError;
    private GraphicsOptionsSettings _appliedGraphicsOptions;// = GraphicsOptionsSettings.Defaults;
    private bool _editingGraphicsOptions;

    private static void AnchorToolbarPopup(Vector2 buttonMin, Vector2 buttonMax)
    {
        var viewport = ImGui.GetMainViewport();
        var size = ImGui.GetWindowSize();
        var max = viewport.Pos + viewport.Size;
        var x = Math.Clamp(buttonMin.X, viewport.Pos.X, Math.Max(viewport.Pos.X, max.X - size.X));
        var y = buttonMax.Y + size.Y <= max.Y ? buttonMax.Y : Math.Max(viewport.Pos.Y, buttonMin.Y - size.Y);
        ImGui.SetWindowPos(new Vector2(x, y));
    }

    //public float TimeOfDayHours => _timeOfDayHours;
    public float EffectiveTimeOfDayHours => _useGameTime && _gameTimeOfDayHours is float gameTime
        ? gameTime : _timeOfDayHours;

    public float AzimuthDegrees => _azimuthDegrees;
    public float ZenithDegrees => _zenithDegrees;
    public bool WireframeEnabled => _wireframeEnabled;
    public bool TaaEnabled => _taaEnabled;
    public bool ProfilingEnabled => _showProfiler;
    public FramePerformanceStatistics? PerformanceStatistics { get; set; }
    public RendererFrameProfile? RendererProfile { get; set; }
    public ProfilerCaptureContext ProfilerContext { get; set; }
    public Action<CameraViewState>? RestoreProfilerView { get; set; }
    public string? LoadedParkName => _loadedParkPath is null ? null : Path.GetFileName(_loadedParkPath);
    public uint DebugView => (uint)_debugView;
    public bool DebugTrackPaths => _debugTrackPaths;
    public bool RideViewpoints => _rideViewpoints;
    public float LookAheadDistance => _lookAheadDistance;
    public float Sharpening => _sharpening;
    public float MipBias => _mipBias;
    public float RidesRenderDistance => _ridesRenderDistance;
    public float SupportsRenderDistance => _supportsRenderDistance;
    public float SceneryRenderDistance => _sceneryRenderDistance;
    public bool ShadowMappingEnabled => _appliedGraphicsOptions.ShadowMappingEnabled;
    public float ShadowRadius => _shadowRadius;
    public uint ShadowResolution => _appliedShadowResolution;
    //public string? LoadedParkPath => _loadedParkPath;
    //public bool HasParkLoadError => _parkLoadError is not null;
    public bool IsParkLoading => _isParkLoading;
    public GraphicsOptionsSettings AppliedGraphicsOptions => _appliedGraphicsOptions;
    public bool AudioMuted => audioMuted;
    public float EffectsVolume => effectsVolume;
    public float MusicVolume => musicVolume;

    private bool HasPendingGraphicsOptions => CaptureGraphicsOptions() != _appliedGraphicsOptions
                                              || _selectedShadowResolution != _appliedShadowResolution
                                              || _graphicsOptionsSaveError is not null;

    private static readonly string[] DebugViewOptions = {
        "None", "Albedo", "Geometry Normal", "Texture Normal", "Specular Roughness", "Specular Metalness", "Specular SSS", "Specular Emission"
    };

    private static readonly string[] ShadowResolutionOptions = { "512", "1024", "2048", "4096" };
    private static readonly string[] CascadeLabels = Enumerable.Range(1, RendererFrameSnapshot.CascadeCount)
        .Select(index => $"Cascade {index}").ToArray();


    public ViewerUiController(
        ILogger<ViewerUiController> logger,
        GraphicsOptionsStore graphicsOptionsStore,
        AudioOptionsStore audioOptionsStore,
        ViewerCommandQueue commands)
    {
        this.logger = logger;
        this.commands = commands;
        this.audioOptionsStore = audioOptionsStore;
        try {
            appliedAudioOptions = audioOptionsStore.Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) {
            ShowAudioError($"Could not load audio settings: {ex.Message}");
        }
        RestoreAudioOptions();

        var settings = graphicsOptionsStore.Load();

        _taaEnabled = settings.TaaEnabled;
        _performanceOverlay = settings.PerformanceOverlay;
        _fieldOfView = settings.FieldOfView;
        _lookAheadDistance = settings.LookAheadDistance;
        _sharpening = settings.Sharpening;
        _mipBias = settings.MipBias;
        _ridesRenderDistance = settings.RidesRenderDistance;
        _supportsRenderDistance = settings.SupportsRenderDistance;
        _sceneryRenderDistance = settings.SceneryRenderDistance;
        _shadowMappingEnabled = settings.ShadowMappingEnabled;
        _shadowRadius = settings.ShadowRadius;
        _appliedShadowResolution = settings.ShadowResolution;
        _selectedShadowResolution = settings.ShadowResolution;
        _appliedGraphicsOptions = settings;
    }

    private void BeginGraphicsOptionsEdit()
    {
        _selectedShadowResolution = _appliedShadowResolution;
        _editingGraphicsOptions = true;
    }

    private void CancelGraphicsOptionsEdit(Action<float> applyFieldOfView)
    {
        _taaEnabled = _appliedGraphicsOptions.TaaEnabled;
        _performanceOverlay = _appliedGraphicsOptions.PerformanceOverlay;
        _fieldOfView = _appliedGraphicsOptions.FieldOfView;
        applyFieldOfView(_fieldOfView);
        _lookAheadDistance = _appliedGraphicsOptions.LookAheadDistance;
        _sharpening = _appliedGraphicsOptions.Sharpening;
        _mipBias = _appliedGraphicsOptions.MipBias;
        _ridesRenderDistance = _appliedGraphicsOptions.RidesRenderDistance;
        _supportsRenderDistance = _appliedGraphicsOptions.SupportsRenderDistance;
        _sceneryRenderDistance = _appliedGraphicsOptions.SceneryRenderDistance;
        _shadowMappingEnabled = _appliedGraphicsOptions.ShadowMappingEnabled;
        _shadowRadius = _appliedGraphicsOptions.ShadowRadius;
        _selectedShadowResolution = _appliedShadowResolution;
        _editingGraphicsOptions = false;
    }

    private void ApplyGraphicsOptions(Action<uint, float> applyShadowSettings, Action<float> applyFieldOfView,
        Action<GraphicsOptionsSettings> saveGraphicsOptions)
    {
        applyShadowSettings(_selectedShadowResolution, _shadowRadius);
        applyFieldOfView(_fieldOfView);

        _appliedShadowResolution = _selectedShadowResolution;
        _appliedGraphicsOptions = CaptureGraphicsOptions();
        _editingGraphicsOptions = false;

        try {
            saveGraphicsOptions(_appliedGraphicsOptions);
            _graphicsOptionsSaveError = null;
        }
        catch (Exception ex) {
            logger.LogError(ex, "Failed to save graphics options");
            _graphicsOptionsSaveError = ex.Message;
        }
    }

    private GraphicsOptionsSettings CaptureGraphicsOptions() => new() {
        TaaEnabled = _taaEnabled,
        PerformanceOverlay = _performanceOverlay,
        FieldOfView = _fieldOfView,
        LookAheadDistance = _lookAheadDistance,
        Sharpening = _sharpening,
        MipBias = _mipBias,
        RidesRenderDistance = _ridesRenderDistance,
        SupportsRenderDistance = _supportsRenderDistance,
        SceneryRenderDistance = _sceneryRenderDistance,
        ShadowMappingEnabled = _shadowMappingEnabled,
        ShadowResolution = _selectedShadowResolution,
        ShadowRadius = _shadowRadius
    };

    private void RestoreAudioOptions()
    {
        audioMuted = appliedAudioOptions.Muted;
        effectsVolume = appliedAudioOptions.EffectsVolume;
        musicVolume = appliedAudioOptions.MusicVolume;
    }

    public void ShowAudioError(string error)
    {
        logger.LogWarning("Audio: {AudioError}", error);
        audioError = error;
        showAudioError = true;
    }

    public void ToggleDebug() => _showDebugPanel = !_showDebugPanel;

    public void ShowUiSpriteError(string error)
    {
        logger.LogWarning("{UiSpriteError}", error);
        _uiSpriteError = error;
        _showUiSpriteError = true;
    }

    public void CloseScreenWindows(Action<float> applyFieldOfView)
    {
        CancelGraphicsOptionsEdit(applyFieldOfView);
        _showGraphicsOptions = false;
        RestoreAudioOptions();
        showAudioOptions = false;
        _showDebugPanel = false;
        _showDebug = false;
        _showProfiler = false;
        _profilerExportStatus = null;
        _showSkyModal = false;
        _showUiSpriteError = false;
        _gameTimeOfDayHours = null;
    }

    public void UnloadPark()
    {
        _loadedParkPath = null;
        _loadingParkPath = null;
        _isParkLoading = false;
        _parkLoadStatus = string.Empty;
    }

    public void BeginParkLoad(string parkPath)
    {
        _isParkLoading = true;
        _loadingParkPath = parkPath;
        _parkLoadStatus = "Loading park file...";
        _parkLoadError = null;
        _showParkLoadError = false;
    }

    public void SetParkLoadStatus(string status) => _parkLoadStatus = status;

    public void CompleteParkLoad(string parkPath)
    {
        _loadedParkPath = parkPath;
        _loadingParkPath = null;
        _isParkLoading = false;
        _parkLoadStatus = string.Empty;
    }

    public void ShowParkLoadError(string? message)
    {
        logger.LogError("Viewer operation failed: {Message}", message);

        _isParkLoading = false;
        _loadingParkPath = null;
        _parkLoadStatus = string.Empty;
        _parkLoadError = message;
        _showParkLoadError = true;
    }

    public void ClearParkAfterLoadFailure(string? message)
    {
        _loadedParkPath = null;
        ShowParkLoadError(message);
    }

    //public void ClearParkLoadError()
    //{
    //    _parkLoadError = null;
    //    _showParkLoadError = false;
    //}

    public void BuildFrameUi(double deltaTime, double activeFrameMilliseconds, float? gameTimeOfDayHours, bool? isPaused, ParkStatusSnapshot? parkStatus, UiSpriteAtlas? sprites, int cameraTileX, int cameraTileY,
        int visibleSections, int totalSections,
        VisibilityQueryMetrics cameraVisibility, ReadOnlySpan<VisibilityQueryMetrics> shadowVisibility,
        IReadOnlyList<RCTTrackElementData> cameraTileTrackElements, Action togglePause,
        CameraMode cameraMode, Action<CameraMode> selectCameraMode, bool peepModeEnabled, string? peepModeStatus,
        Action togglePeepMode, Action<uint, float> applyShadowSettings,
        Action<float> applyFieldOfView, Action<GraphicsOptionsSettings> saveGraphicsOptions, bool wireframeAvailable = true)
    {
        _gameTimeOfDayHours = gameTimeOfDayHours;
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
                var graphicsOptionsWereOpen = _showGraphicsOptions;
                ImGui.MenuItem("Graphics Options", string.Empty, ref _showGraphicsOptions);
                if (!graphicsOptionsWereOpen && _showGraphicsOptions)
                    BeginGraphicsOptionsEdit();
                else if (graphicsOptionsWereOpen && !_showGraphicsOptions)
                    CancelGraphicsOptionsEdit(applyFieldOfView);
                var audioOptionsWereOpen = showAudioOptions;
                ImGui.MenuItem("Audio Options", string.Empty, ref showAudioOptions);
                if (audioOptionsWereOpen && !showAudioOptions)
                    RestoreAudioOptions();
                ImGui.MenuItem("Debug Options", "F3", ref _showDebugPanel);
                ImGui.EndPopup();
            }
            ImGui.PopStyleColor();

            if (_showSkyModal) {
                ImGui.OpenPopup("Sky settings");
                _showSkyModal = false;
            }
            ImGui.PushStyleColor(ImGuiCol.ModalWindowDimBg, new Vector4(0.0f, 0.0f, 0.0f, 0.0f));
            var skyModalVisible = ImGui.BeginPopupModal("Sky settings", ImGuiWindowFlags.AlwaysAutoResize);
            ImGui.PopStyleColor();
            if (skyModalVisible) {
                ImGui.Checkbox("Use game time", ref _useGameTime);
                ImGui.BeginDisabled(_useGameTime);
                ImGui.SliderFloat("Time of day", ref _timeOfDayHours, 0.0f, 24.0f, "%.1f h");
                ImGui.EndDisabled();
                ImGui.SliderFloat("Azimuth", ref _azimuthDegrees, 0.0f, 360.0f, "%.0f°");
                ImGui.SliderFloat("Zenith", ref _zenithDegrees, 0.0f, 90.0f, "%.0f°");
                if (ImGui.Button("Close"))
                    ImGui.CloseCurrentPopup();
                ImGui.EndPopup();
            }
        }
        ImGui.End();
        var (hudTop, hudBottom) = ParkStatusHud.Draw(parkStatus, _fpsText, _performanceOverlay, sprites,
            () => _showSkyModal = true);
        if (_showDebugPanel) {
            if (toolbarMax.X > viewport.Pos.X + Math.Max(0.0f, viewport.Size.X - 240.0f))
                hudTop = Math.Max(hudTop, toolbarMax.Y);
            DrawDebugPanel(hudTop, hudBottom, wireframeAvailable);
        }
        if (_showProfiler)
            DrawProfiler();

        if (_showUiSpriteError) {
            if (ImGui.Begin("UI sprite assets", ref _showUiSpriteError, ImGuiWindowFlags.AlwaysAutoResize)) {
                ImGui.TextWrapped(_uiSpriteError ?? string.Empty);
                if (ImGui.Button("OK"))
                    _showUiSpriteError = false;
            }
            ImGui.End();
        }

        if (_showDebug)
            DrawDebugOverlay(cameraTileX, cameraTileY, visibleSections, totalSections, cameraVisibility, shadowVisibility,
                cameraTileTrackElements);

        if (peepModeEnabled || peepModeStatus is not null)
            DrawPeepModeOverlay(peepModeEnabled, peepModeStatus);

        DrawCommonWindows(applyShadowSettings, applyFieldOfView, saveGraphicsOptions);
    }

    public void BuildMenuUi(Action showConfiguration,
        Action<uint, float> applyShadowSettings, Action<float> applyFieldOfView,
        Action<GraphicsOptionsSettings> saveGraphicsOptions)
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.GetCenter(), ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        if (ImGui.Begin("RCT3DViewer", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse)) {
            ImGui.BeginDisabled(_isParkLoading);
            if (ImGui.Button("Load Park", new Vector2(240.0f, 0.0f)))
                OpenParkPicker(commands.LoadPark);
            if (ImGui.Button("Graphics Options", new Vector2(240.0f, 0.0f))) {
                if (!_showGraphicsOptions)
                    BeginGraphicsOptionsEdit();
                _showGraphicsOptions = true;
            }
            if (ImGui.Button("Audio Options", new Vector2(240.0f, 0.0f)))
                showAudioOptions = true;
            if (ImGui.Button("Configuration", new Vector2(240.0f, 0.0f)))
                showConfiguration();
            ImGui.EndDisabled();
            if (ImGui.Button("Exit", new Vector2(240.0f, 0.0f)))
                commands.Exit();
        }
        ImGui.End();
        DrawCommonWindows(applyShadowSettings, applyFieldOfView, saveGraphicsOptions);
    }

    private void DrawCommonWindows(Action<uint, float> applyShadowSettings, Action<float> applyFieldOfView,
        Action<GraphicsOptionsSettings> saveGraphicsOptions)
    {
        if (_showParkLoadError) {
            var errorWindowVisible = ImGui.Begin("Viewer error", ref _showParkLoadError, ImGuiWindowFlags.AlwaysAutoResize);
            if (errorWindowVisible) {
                ImGui.TextWrapped(_parkLoadError ?? "The park could not be loaded.");
                if (ImGui.Button("OK"))
                    _showParkLoadError = false;
            }
            ImGui.End();
        }

        if (_showGraphicsOptions) {
            if (!_editingGraphicsOptions)
                BeginGraphicsOptionsEdit();
            var graphicsOptionsWereOpen = _showGraphicsOptions;
            var graphicsOptionsVisible = ImGui.Begin("Graphics Options", ref _showGraphicsOptions, ImGuiWindowFlags.AlwaysAutoResize);
            if (graphicsOptionsVisible) {
                ImGui.Checkbox("TAA", ref _taaEnabled);
                ImGui.Checkbox("Performance Overlay", ref _performanceOverlay);
                if (ImGui.SliderFloat("FOV", ref _fieldOfView, 30.0f, 120.0f, "%.0f°"))
                    applyFieldOfView(_fieldOfView);
                ImGui.SliderFloat("Look-Ahead Distance", ref _lookAheadDistance, 0.0f, 12.0f, "%.1f", ImGuiSliderFlags.AlwaysClamp);
                ImGui.SliderFloat("Sharpening", ref _sharpening, 0.0f, 1.0f, "%.2f");
                ImGui.SliderFloat("Mip Bias", ref _mipBias, -2.0f, 0.0f, "%.2f");
                ImGui.SeparatorText("Render Distance");
                ImGui.SliderFloat("Rides", ref _ridesRenderDistance, 0.0f, 400.0f, "%.1f", ImGuiSliderFlags.AlwaysClamp);
                ImGui.SliderFloat("Supports", ref _supportsRenderDistance, 0.0f, 400.0f, "%.1f", ImGuiSliderFlags.AlwaysClamp);
                ImGui.SliderFloat("Scenery", ref _sceneryRenderDistance, 0.0f, 400.0f, "%.1f", ImGuiSliderFlags.AlwaysClamp);
                ImGui.TextDisabled("World-space units; 0.0 = unlimited. Supports includes path supports.");
                ImGui.SeparatorText("Shadows");
                ImGui.Checkbox("Shadow Mapping", ref _shadowMappingEnabled);
                var shadowResolutionIndex = _selectedShadowResolution switch {
                    512 => 0,
                    1024 => 1,
                    2048 => 2,
                    4096 => 3,
                    _ => 2
                };
                if (ImGui.Combo("Resolution", ref shadowResolutionIndex, ShadowResolutionOptions, ShadowResolutionOptions.Length))
                    _selectedShadowResolution = (uint)(512 << shadowResolutionIndex);
                ImGui.SliderFloat("Radius", ref _shadowRadius, 16.0f, 512.0f, "%.0f");
                if (_graphicsOptionsSaveError is not null)
                    ImGui.TextWrapped($"Settings are active but could not be saved: {_graphicsOptionsSaveError}");
                ImGui.Separator();
                ImGui.BeginDisabled(!HasPendingGraphicsOptions);
                if (ImGui.Button("Apply"))
                    ApplyGraphicsOptions(applyShadowSettings, applyFieldOfView, saveGraphicsOptions);
                ImGui.EndDisabled();
                ImGui.SameLine();
                if (ImGui.Button("Cancel")) {
                    CancelGraphicsOptionsEdit(applyFieldOfView);
                    _showGraphicsOptions = false;
                }
            }
            ImGui.End();
            if (graphicsOptionsWereOpen && !_showGraphicsOptions)
                CancelGraphicsOptionsEdit(applyFieldOfView);
        }

        if (showAudioError) {
            if (ImGui.Begin("Audio error", ref showAudioError, ImGuiWindowFlags.AlwaysAutoResize)) {
                ImGui.TextWrapped(audioError ?? string.Empty);
                if (ImGui.Button("OK"))
                    showAudioError = false;
            }
            ImGui.End();
        }

        if (showAudioOptions) {
            var wasOpen = showAudioOptions;
            if (ImGui.Begin("Audio Options", ref showAudioOptions, ImGuiWindowFlags.AlwaysAutoResize)) {
                ImGui.Checkbox("Mute", ref audioMuted);
                ImGui.SliderFloat("Vehicle effects", ref effectsVolume, 0.0f, 1.0f, "%.2f", ImGuiSliderFlags.AlwaysClamp);
                ImGui.SliderFloat("Ride music", ref musicVolume, 0.0f, 1.0f, "%.2f", ImGuiSliderFlags.AlwaysClamp);
                if (ImGui.Button("Apply")) {
                    var settings = new AudioOptionsSettings { Muted = audioMuted, EffectsVolume = effectsVolume, MusicVolume = musicVolume };
                    try {
                        audioOptionsStore.Save(settings);
                        appliedAudioOptions = settings;
                        showAudioOptions = false;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                        ShowAudioError($"Could not save audio settings: {ex.Message}");
                    }
                }
                ImGui.SameLine();
                if (ImGui.Button("Cancel")) {
                    RestoreAudioOptions();
                    showAudioOptions = false;
                }
            }
            ImGui.End();
            if (wasOpen && !showAudioOptions)
                RestoreAudioOptions();
        }

        if (_isParkLoading)
            DrawParkLoadingPanel();
    }

    private void DrawDebugPanel(float top, float bottom, bool wireframeAvailable)
    {
        var viewport = ImGui.GetMainViewport();
        var height = Math.Max(0.0f, bottom - top);
        if (height <= 0.0f || viewport.Size.X <= 0.0f)
            return;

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
            ImGui.Checkbox("Performance profiler", ref _showProfiler);
            ImGui.BeginDisabled(!wireframeAvailable);
            ImGui.Checkbox("Wireframe", ref _wireframeEnabled);
            ImGui.EndDisabled();
            ImGui.Checkbox("Debug track paths", ref _debugTrackPaths);
            ImGui.Checkbox("Ride Viewpoints", ref _rideViewpoints);
        }
        ImGui.End();
        ImGui.PopStyleVar();
    }

    private void DrawProfiler()
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowSize(new Vector2(Math.Min(480.0f, viewport.WorkSize.X), Math.Min(400.0f, viewport.WorkSize.Y)), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Performance profiler", ref _showProfiler, ImGuiWindowFlags.NoSavedSettings)) {
            var stats = PerformanceStatistics;
            var renderer = RendererProfile;
            ImGui.BeginDisabled(stats is not { Enabled: true } || renderer is not { HasCompletedFrame: true });
            if (ImGui.Button("Export snapshot..."))
                ExportProfilerSnapshot(stats!, renderer!);
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(RestoreProfilerView is null);
            if (ImGui.Button("Restore view..."))
                RestoreProfilerSnapshot();
            ImGui.EndDisabled();
            if (_profilerExportStatus is not null) {
                if (_profilerExportFailed)
                    ImGui.TextWrapped(_profilerExportStatus);
                else {
                    ImGui.PushTextWrapPos();
                    ImGui.TextDisabled(_profilerExportStatus);
                    ImGui.PopTextWrapPos();
                }
            }
            if (ImGui.BeginTabBar("Profiler sections")) {
                if (ImGui.BeginTabItem("Overview")) {
                    ImGui.TextDisabled("Milliseconds: average / p95 (up to 240 frames)");
                    ImGui.TextUnformatted(stats?.Overview ?? "Waiting for completed frames");
                    ImGui.TextDisabled("GPU timing is delayed; frame interval includes pacing.");
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem("CPU")) {
                    ImGui.TextDisabled("Milliseconds: average / p95");
                    if (ImGui.CollapsingHeader("Frame phases", ImGuiTreeNodeFlags.DefaultOpen))
                        ImGui.TextUnformatted(stats?.CpuPhases ?? "Waiting for completed frames");
                    if (ImGui.CollapsingHeader("Renderer breakdown")) {
                        ImGui.TextUnformatted(renderer?.CpuSummary ?? "Waiting for completed submissions");
                        ImGui.TextDisabled("Indented phases are part of renderer recording.");
                        if (ImGui.TreeNode("Shadow cascades")) {
                            ImGui.TextUnformatted(renderer?.ShadowTimingSummary ?? "Waiting for completed submissions");
                            ImGui.TreePop();
                        }
                    }
                    if (ImGui.CollapsingHeader("Scenery breakdown")) {
                        ImGui.TextDisabled("Timings: rolling average / p95; work: latest submission");
                        ImGui.TextUnformatted(renderer?.SceneryTypeSummary ?? "Waiting for completed submissions");
                        if (renderer is { HasCompletedFrame: true } && renderer.Completed.ShadowsEnabled) {
                            for (var i = 0; i < RendererFrameSnapshot.CascadeCount; i++) {
                                if (ImGui.TreeNode(CascadeLabels[i])) {
                                    ImGui.TextUnformatted(renderer.CascadeSceneryTypeSummaries[i]);
                                    ImGui.TreePop();
                                }
                            }
                        }
                    }
                    if (ImGui.CollapsingHeader("Synchronization waits"))
                        ImGui.TextUnformatted(stats?.Waits ?? "Waiting for completed frames");
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem("Draws")) {
                    ImGui.TextDisabled("Submitted: draws / instances / triangles");
                    ImGui.SeparatorText("Main pass");
                    ImGui.TextUnformatted(renderer?.MainWorkSummary ?? "Waiting for completed submissions");
                    ImGui.SeparatorText("Shadows");
                    ImGui.TextUnformatted(renderer?.ShadowWorkSummary ?? "Waiting for completed submissions");
                    if (renderer is { HasCompletedFrame: true } && renderer.Completed.ShadowsEnabled) {
                        for (var i = 0; i < RendererFrameSnapshot.CascadeCount; i++) {
                            if (ImGui.TreeNode(CascadeLabels[i])) {
                                ImGui.TextUnformatted(renderer.CascadeWorkSummaries[i]);
                                ImGui.TreePop();
                            }
                        }
                    }
                    ImGui.TextDisabled("Excludes UI draws and compute dispatches.");
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem("Visibility")) {
                    ImGui.TextDisabled("Regions: visible / total");
                    ImGui.TextDisabled("Tests: node / leaf / plane; accepted / rejected subtrees");
                    ImGui.TextUnformatted(renderer?.VisibilitySummary ?? "Waiting for completed submissions");
                    ImGui.EndTabItem();
                }
                ImGui.EndTabBar();
            }
        }
        ImGui.End();
    }

    private void ExportProfilerSnapshot(FramePerformanceStatistics statistics, RendererFrameProfile renderer)
    {
        try {
            var snapshot = ProfilerSnapshotExporter.Capture(statistics, renderer, ProfilerContext);
            var result = Dialog.FileSave("json", string.Empty);
            if (result.IsError) {
                _profilerExportFailed = true;
                _profilerExportStatus = $"Export failed: {result.ErrorMessage}";
                logger.LogError("Profiler export dialog failed: {Error}", result.ErrorMessage);
            }
            else if (result.IsOk) {
                File.WriteAllText(result.Path, snapshot);
                _profilerExportFailed = false;
                _profilerExportStatus = $"Exported: {result.Path}";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Text.Json.JsonException or DllNotFoundException or EntryPointNotFoundException) {
            logger.LogError(ex, "Failed to export profiler snapshot");
            _profilerExportFailed = true;
            _profilerExportStatus = $"Export failed: {ex.Message}";
        }
        finally {
            statistics.DiscardDialogTiming();
        }
    }

    private void RestoreProfilerSnapshot()
    {
        try {
            var result = Dialog.FileOpen("json", string.Empty);
            if (result.IsError) {
                _profilerExportFailed = true;
                _profilerExportStatus = $"Restore failed: {result.ErrorMessage}";
                logger.LogError("Profiler restore dialog failed: {Error}", result.ErrorMessage);
            }
            else if (result.IsOk) {
                var saved = ProfilerViewRestore.Read(result.Path);
                RestoreProfilerView!(saved.Camera);
                var warnings = new List<string>();
                if (!string.Equals(saved.ParkName, LoadedParkName, StringComparison.OrdinalIgnoreCase))
                    warnings.Add("park differs from snapshot");
                if (saved.Width != ProfilerContext.Width || saved.Height != ProfilerContext.Height)
                    warnings.Add("resolution differs");
                if (MathF.Abs(saved.FieldOfView - ProfilerContext.FieldOfViewDegrees) > 0.001f)
                    warnings.Add("field of view differs");
                if (saved.Camera.Mode == CameraMode.Peep)
                    warnings.Add("peep view restored as detached free fly");
                _profilerExportFailed = false;
                _profilerExportStatus = warnings.Count == 0 ? "View restored." : $"View restored; {string.Join(", ", warnings)}.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Text.Json.JsonException or DllNotFoundException or EntryPointNotFoundException) {
            logger.LogError(ex, "Failed to restore profiler view");
            _profilerExportFailed = true;
            _profilerExportStatus = $"Restore failed: {ex.Message}";
        }
        finally {
            PerformanceStatistics?.DiscardDialogTiming();
        }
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
                ImGui.TextWrapped(status);
            else if (enabled) {
                ImGui.TextUnformatted("Peep Mode | WASD walk | Shift run | E ride | P exit");
            }
        }
        ImGui.End();
    }

    private static void DrawDebugOverlay(int tileX, int tileY, int visibleSections, int totalSections,
        VisibilityQueryMetrics cameraVisibility, ReadOnlySpan<VisibilityQueryMetrics> shadowVisibility,
        IReadOnlyList<RCTTrackElementData> trackElements)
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
        var viewport = ImGui.GetMainViewport();

        ImGui.SetNextWindowPos(viewport.GetCenter(), ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowBgAlpha(0.94f);
        if (ImGui.Begin("Loading park", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoInputs)) {
            ImGui.TextUnformatted("Loading park");
            ImGui.Separator();
            ImGui.TextWrapped(_parkLoadStatus);
            if (_loadingParkPath is not null)
                ImGui.TextDisabled(Path.GetFileName(_loadingParkPath));
        }
        ImGui.End();
    }

    private void OpenParkPicker(Action<string> loadPark)
    {
        if (_isParkLoading) return;

        var defaultPath = _loadedParkPath is null ? string.Empty : Path.GetDirectoryName(_loadedParkPath) ?? string.Empty;

        try {
            var result = Dialog.FileOpen("park", defaultPath);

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
}
