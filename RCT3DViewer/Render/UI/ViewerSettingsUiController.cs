using ImGuiNET;
using Microsoft.Extensions.Logging;
using RCT3D.Configuration;
using System.Numerics;
using System.Text.Json;

namespace RCT3D.Render.UI;

internal sealed class ViewerSettingsUiController
{
    private static readonly string[] ShadowResolutionOptions = ["512", "1024", "2048", "4096"];

    private readonly ILogger logger;
    private readonly GraphicsOptionsStore graphicsOptionsStore;
    private readonly AudioOptionsStore audioOptionsStore;

    private AudioOptionsSettings appliedAudioOptions = new();
    private bool showAudioOptions;
    private bool audioMuted;
    private float effectsVolume = 1.0f;
    private float musicVolume = 1.0f;
    private bool showGraphicsOptions;
    private bool taaEnabled;
    private bool bloomEnabled;
    private bool volumetricEnabled;
    private bool ssaoEnabled;
    private bool pointLightsEnabled;
    private bool weatherOcclusionEnabled;
    private float bloomStrength;
    private bool performanceOverlay;
    private float fieldOfView;
    private float lookAheadDistance;
    private float lod1Distance;
    private float lod2Distance;
    private float sharpening;
    private float mipBias;
    private float ridesRenderDistance;
    private float rideVehiclesRenderDistance;
    private float supportsRenderDistance;
    private float sceneryRenderDistance;
    private float peepsRenderDistance;
    private bool shadowMappingEnabled;
    private float shadowRadius;
    private uint appliedShadowResolution;
    private uint selectedShadowResolution;
    private string? graphicsOptionsSaveError;
    private GraphicsOptionsSettings appliedGraphicsOptions;
    private bool editingGraphicsOptions;

    public bool TaaEnabled => taaEnabled;
    public bool BloomEnabled => bloomEnabled;
    public bool VolumetricEnabled => volumetricEnabled;
    public bool SsaoSupported { get; set; }
    public bool SsaoEnabled => SsaoSupported && ssaoEnabled;
    public bool PointLightsEnabled => pointLightsEnabled;
    public bool WeatherOcclusionEnabled => weatherOcclusionEnabled;
    public float BloomStrength => bloomStrength;
    public bool PerformanceOverlay => performanceOverlay;
    public float LookAheadDistance => lookAheadDistance;
    public float Lod1Distance => lod1Distance;
    public float Lod2Distance => lod2Distance;
    public float Sharpening => sharpening;
    public float MipBias => mipBias;
    public float RidesRenderDistance => ridesRenderDistance;
    public float RideVehiclesRenderDistance => rideVehiclesRenderDistance;
    public float SupportsRenderDistance => supportsRenderDistance;
    public float SceneryRenderDistance => sceneryRenderDistance;
    public float PeepsRenderDistance => peepsRenderDistance;
    public bool ShadowMappingEnabled => appliedGraphicsOptions.ShadowMappingEnabled;
    public float ShadowRadius => shadowRadius;
    public uint ShadowResolution => appliedShadowResolution;
    public GraphicsOptionsSettings AppliedGraphicsOptions => appliedGraphicsOptions;
    public bool AudioMuted => audioMuted;
    public float EffectsVolume => effectsVolume;
    public float MusicVolume => musicVolume;

    private bool HasPendingGraphicsOptions => CaptureGraphicsOptions() != appliedGraphicsOptions
                                               || selectedShadowResolution != appliedShadowResolution
                                               || graphicsOptionsSaveError is not null;

    public ViewerSettingsUiController(
        ILogger<ViewerSettingsUiController> logger,
        GraphicsOptionsStore graphicsOptionsStore,
        AudioOptionsStore audioOptionsStore)
    {
        this.logger = logger;
        this.graphicsOptionsStore = graphicsOptionsStore;
        this.audioOptionsStore = audioOptionsStore;

        try {
            appliedAudioOptions = audioOptionsStore.Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            logger.LogWarning(ex, "Could not load audio settings");
        }

        RestoreAudioOptions();

        var settings = graphicsOptionsStore.Load();
        taaEnabled = settings.TaaEnabled;
        bloomEnabled = settings.BloomEnabled;
        volumetricEnabled = settings.VolumetricEnabled;
        ssaoEnabled = settings.SsaoEnabled;
        pointLightsEnabled = settings.PointLightsEnabled;
        weatherOcclusionEnabled = settings.WeatherOcclusionEnabled;
        bloomStrength = settings.BloomStrength;
        performanceOverlay = settings.PerformanceOverlay;
        fieldOfView = settings.FieldOfView;
        lookAheadDistance = settings.LookAheadDistance;
        lod1Distance = settings.Lod1Distance;
        lod2Distance = settings.Lod2Distance;
        sharpening = settings.Sharpening;
        mipBias = settings.MipBias;
        ridesRenderDistance = settings.RidesRenderDistance;
        rideVehiclesRenderDistance = settings.RideVehiclesRenderDistance;
        supportsRenderDistance = settings.SupportsRenderDistance;
        sceneryRenderDistance = settings.SceneryRenderDistance;
        peepsRenderDistance = settings.PeepsRenderDistance;
        shadowMappingEnabled = settings.ShadowMappingEnabled;
        shadowRadius = settings.ShadowRadius;
        appliedShadowResolution = settings.ShadowResolution;
        selectedShadowResolution = settings.ShadowResolution;
        appliedGraphicsOptions = settings;
    }


    public void CloseScreenWindows(Action<float> applyFieldOfView)
    {
        CancelGraphicsOptionsEdit(applyFieldOfView);
        showGraphicsOptions = false;
        RestoreAudioOptions();
        showAudioOptions = false;
    }

    public void OpenGraphicsOptions()
    {
        if (!showGraphicsOptions)
            BeginGraphicsOptionsEdit();

        showGraphicsOptions = true;
    }

    public void OpenAudioOptions() => showAudioOptions = true;

    public void DrawOptionsMenu(Action<float> applyFieldOfView)
    {
        var graphicsOptionsWereOpen = showGraphicsOptions;

        ImGui.MenuItem("Graphics Options", string.Empty, ref showGraphicsOptions);
        if (!graphicsOptionsWereOpen && showGraphicsOptions)
            BeginGraphicsOptionsEdit();
        else if (graphicsOptionsWereOpen && !showGraphicsOptions)
            CancelGraphicsOptionsEdit(applyFieldOfView);

        var audioOptionsWereOpen = showAudioOptions;
        ImGui.MenuItem("Audio Options", string.Empty, ref showAudioOptions);
        if (audioOptionsWereOpen && !showAudioOptions)
            RestoreAudioOptions();
    }

    public void DrawWindows(Action<uint, float> applyShadowSettings, Action<float> applyFieldOfView)
    {
        if (showGraphicsOptions) {
            if (!editingGraphicsOptions)
                BeginGraphicsOptionsEdit();
            var graphicsOptionsWereOpen = showGraphicsOptions;
            var viewport = ImGui.GetMainViewport();
            UiMessages.ConstrainWindowToViewport();
            ImGui.SetNextWindowPos(viewport.WorkPos + viewport.WorkSize * 0.5f, ImGuiCond.Appearing, new Vector2(0.5f));
            ImGui.SetNextWindowSize(Vector2.Min(new Vector2(560.0f, 460.0f), Vector2.Max(viewport.WorkSize * 0.9f, Vector2.One)), ImGuiCond.Always);
            var graphicsOptionsVisible = ImGui.Begin("Graphics Options", ref showGraphicsOptions,
                ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse);
            if (graphicsOptionsVisible) {
                var footerHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;
                if (ImGui.BeginChild("Graphics settings", new Vector2(0.0f, -footerHeight))) {
                    ImGui.PushItemWidth(ImGui.GetContentRegionAvail().X * 0.6f);
                    if (ImGui.BeginTabBar("Graphics tabs", ImGuiTabBarFlags.FittingPolicyScroll)) {

                        if (ImGui.BeginTabItem("Effects")) {
                            ImGui.SeparatorText("Lighting");
                            ImGui.Checkbox("Volumetric Lighting", ref volumetricEnabled);
                            ImGui.Checkbox("Point Lights", ref pointLightsEnabled);
                            ImGui.SetItemTooltip("Local illumination from lamps and scenery; other lighting remains active.");
                            ImGui.BeginDisabled(!SsaoSupported);
                            var displayedSsao = SsaoEnabled;
                            if (ImGui.Checkbox("SSAO", ref displayedSsao))
                                ssaoEnabled = displayedSsao;
                            ImGui.EndDisabled();
                            if (!SsaoSupported)
                                UiMessages.TextWrapped("SSAO requires GPU support for its Vulkan storage images.");
                            ImGui.Checkbox("Weather Occlusion", ref weatherOcclusionEnabled);
                            ImGui.SetItemTooltip("Overhead geometry shelters rain, snow and surface effects. Disabling this does not disable weather.");
                            
                            ImGui.Spacing();
                            ImGui.SeparatorText("Bloom");
                            ImGui.Indent();
                            ImGui.Checkbox("Enabled##01", ref bloomEnabled);
                            ImGui.BeginDisabled(!bloomEnabled);
                            ImGui.SliderFloat("Strength", ref bloomStrength, 0.0f, 8.0f, "%.1f%%", ImGuiSliderFlags.AlwaysClamp);
                            ImGui.EndDisabled();
                            ImGui.Unindent();

                            ImGui.Spacing();
                            ImGui.SeparatorText("TAA");
                            ImGui.Indent();
                            ImGui.Checkbox("Enabled##02", ref taaEnabled);
                            ImGui.SetItemTooltip("Temporal anti-aliasing reduces jagged edges using previous frames.");
                            ImGui.BeginDisabled(!taaEnabled);
                            ImGui.SliderFloat("Sharpening", ref sharpening, 0.0f, 1.0f, "%.2f");
                            ImGui.EndDisabled();
                            ImGui.Unindent();

                            ImGui.Spacing();
                            ImGui.SeparatorText("Other");
                            ImGui.SliderFloat("Mip Bias", ref mipBias, -2.0f, 0.0f, "%.2f");
                            ImGui.SetItemTooltip("More negative values use sharper texture detail, but may increase shimmering.");
                            ImGui.EndTabItem();
                        }
                        if (ImGui.BeginTabItem("View")) {
                            ImGui.SeparatorText("Camera");
                            if (ImGui.SliderFloat("Field of View", ref fieldOfView, 30.0f, 120.0f, "%.0f°"))
                                applyFieldOfView(fieldOfView);
                            ImGui.SliderFloat("Look-Ahead Distance", ref lookAheadDistance, 0.0f, 12.0f, "%.1f", ImGuiSliderFlags.AlwaysClamp);
                            ImGui.SeparatorText("Level of Detail");
                            if (ImGui.SliderFloat("LOD 1 Distance", ref lod1Distance, 8.0f, 200.0f, "%.1f", ImGuiSliderFlags.AlwaysClamp))
                                lod1Distance = Math.Min(lod1Distance, lod2Distance);
                            if (ImGui.SliderFloat("LOD 2 Distance", ref lod2Distance, 8.0f, 400.0f, "%.1f", ImGuiSliderFlags.AlwaysClamp))
                                lod2Distance = Math.Max(lod2Distance, lod1Distance);
                            UiMessages.TextWrapped("World-space distances for ride tracks and supports.");
                            ImGui.EndTabItem();
                        }
                        if (ImGui.BeginTabItem("Render Distance")) {
                            ImGui.SeparatorText("Visibility");
                            ImGui.SliderFloat("Rides", ref ridesRenderDistance, 0.0f, 400.0f, "%.1f", ImGuiSliderFlags.AlwaysClamp);
                            ImGui.SliderFloat("Ride Vehicles", ref rideVehiclesRenderDistance, 0.0f, 400.0f, "%.1f", ImGuiSliderFlags.AlwaysClamp);
                            ImGui.SliderFloat("Supports", ref supportsRenderDistance, 0.0f, 400.0f, "%.1f", ImGuiSliderFlags.AlwaysClamp);
                            ImGui.SliderFloat("Scenery", ref sceneryRenderDistance, 0.0f, 400.0f, "%.1f", ImGuiSliderFlags.AlwaysClamp);
                            ImGui.SliderFloat("Peeps", ref peepsRenderDistance, 0.0f, 400.0f, "%.1f", ImGuiSliderFlags.AlwaysClamp);
                            UiMessages.TextWrapped("World-space units; 0.0 = unlimited. Supports includes path supports.");
                            ImGui.EndTabItem();
                        }
                        if (ImGui.BeginTabItem("Shadows")) {
                            ImGui.SeparatorText("Shadow Quality");
                            ImGui.Checkbox("Shadow Mapping", ref shadowMappingEnabled);
                            var shadowResolutionIndex = selectedShadowResolution switch {
                                512 => 0,
                                1024 => 1,
                                2048 => 2,
                                4096 => 3,
                                _ => 2
                            };
                            if (ImGui.Combo("Resolution", ref shadowResolutionIndex, ShadowResolutionOptions, ShadowResolutionOptions.Length))
                                selectedShadowResolution = (uint)(512 << shadowResolutionIndex);
                            ImGui.SliderFloat("Radius", ref shadowRadius, 16.0f, 512.0f, "%.0f");
                            ImGui.SetItemTooltip("World-space shadow coverage around the camera; larger values spread the available detail over more area.");
                            ImGui.EndTabItem();
                        }
                        if (ImGui.BeginTabItem("Advanced")) {
                            ImGui.SeparatorText("Diagnostics");
                            ImGui.Checkbox("Performance Overlay", ref performanceOverlay);
                            ImGui.EndTabItem();
                        }
                        ImGui.EndTabBar();
                    }
                    ImGui.PopItemWidth();
                    if (graphicsOptionsSaveError is not null) {
                        ImGui.Separator();
                        UiMessages.TextWrapped($"Settings are active but could not be saved: {graphicsOptionsSaveError}");
                    }
                }
                ImGui.EndChild();
                ImGui.Separator();
                ImGui.BeginDisabled(!HasPendingGraphicsOptions);
                if (ImGui.Button("Apply"))
                    ApplyGraphicsOptions(applyShadowSettings, applyFieldOfView);
                ImGui.EndDisabled();
                ImGui.SameLine();
                if (ImGui.Button("Cancel")) {
                    CancelGraphicsOptionsEdit(applyFieldOfView);
                    showGraphicsOptions = false;
                }
            }
            ImGui.End();
            if (graphicsOptionsWereOpen && !showGraphicsOptions)
                CancelGraphicsOptionsEdit(applyFieldOfView);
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
                        logger.LogWarning(ex, "Could not save audio settings");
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
    }

    private void BeginGraphicsOptionsEdit()
    {
        selectedShadowResolution = appliedShadowResolution;
        editingGraphicsOptions = true;
    }

    private void CancelGraphicsOptionsEdit(Action<float> applyFieldOfView)
    {
        taaEnabled = appliedGraphicsOptions.TaaEnabled;
        bloomEnabled = appliedGraphicsOptions.BloomEnabled;
        volumetricEnabled = appliedGraphicsOptions.VolumetricEnabled;
        ssaoEnabled = appliedGraphicsOptions.SsaoEnabled;
        pointLightsEnabled = appliedGraphicsOptions.PointLightsEnabled;
        weatherOcclusionEnabled = appliedGraphicsOptions.WeatherOcclusionEnabled;
        bloomStrength = appliedGraphicsOptions.BloomStrength;
        performanceOverlay = appliedGraphicsOptions.PerformanceOverlay;
        fieldOfView = appliedGraphicsOptions.FieldOfView;
        applyFieldOfView(fieldOfView);
        lookAheadDistance = appliedGraphicsOptions.LookAheadDistance;
        lod1Distance = appliedGraphicsOptions.Lod1Distance;
        lod2Distance = appliedGraphicsOptions.Lod2Distance;
        sharpening = appliedGraphicsOptions.Sharpening;
        mipBias = appliedGraphicsOptions.MipBias;
        ridesRenderDistance = appliedGraphicsOptions.RidesRenderDistance;
        rideVehiclesRenderDistance = appliedGraphicsOptions.RideVehiclesRenderDistance;
        supportsRenderDistance = appliedGraphicsOptions.SupportsRenderDistance;
        sceneryRenderDistance = appliedGraphicsOptions.SceneryRenderDistance;
        peepsRenderDistance = appliedGraphicsOptions.PeepsRenderDistance;
        shadowMappingEnabled = appliedGraphicsOptions.ShadowMappingEnabled;
        shadowRadius = appliedGraphicsOptions.ShadowRadius;
        selectedShadowResolution = appliedShadowResolution;
        editingGraphicsOptions = false;
    }

    private void ApplyGraphicsOptions(Action<uint, float> applyShadowSettings, Action<float> applyFieldOfView)
    {
        applyShadowSettings(selectedShadowResolution, shadowRadius);
        applyFieldOfView(fieldOfView);

        appliedShadowResolution = selectedShadowResolution;
        appliedGraphicsOptions = CaptureGraphicsOptions();
        editingGraphicsOptions = false;

        try {
            graphicsOptionsStore.Save(appliedGraphicsOptions);
            graphicsOptionsSaveError = null;
        }
        catch (Exception ex) {
            logger.LogError(ex, "Failed to save graphics options");
            graphicsOptionsSaveError = ex.Message;
        }
    }

    private GraphicsOptionsSettings CaptureGraphicsOptions() => new() {
        TaaEnabled = taaEnabled,
        BloomEnabled = bloomEnabled,
        VolumetricEnabled = volumetricEnabled,
        SsaoEnabled = ssaoEnabled,
        PointLightsEnabled = pointLightsEnabled,
        WeatherOcclusionEnabled = weatherOcclusionEnabled,
        BloomStrength = bloomStrength,
        PerformanceOverlay = performanceOverlay,
        FieldOfView = fieldOfView,
        LookAheadDistance = lookAheadDistance,
        Lod1Distance = lod1Distance,
        Lod2Distance = lod2Distance,
        Sharpening = sharpening,
        MipBias = mipBias,
        RidesRenderDistance = ridesRenderDistance,
        RideVehiclesRenderDistance = rideVehiclesRenderDistance,
        SupportsRenderDistance = supportsRenderDistance,
        SceneryRenderDistance = sceneryRenderDistance,
        PeepsRenderDistance = peepsRenderDistance,
        ShadowMappingEnabled = shadowMappingEnabled,
        ShadowResolution = selectedShadowResolution,
        ShadowRadius = shadowRadius
    };

    private void RestoreAudioOptions()
    {
        audioMuted = appliedAudioOptions.Muted;
        effectsVolume = appliedAudioOptions.EffectsVolume;
        musicVolume = appliedAudioOptions.MusicVolume;
    }
}
