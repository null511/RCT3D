using ImGuiNET;
using Microsoft.Extensions.Logging;
using NativeFileDialogSharp;
using RCT3D.Configuration;
using RCT3D.Render.UI;
using Silk.NET.Vulkan;

namespace RCT3D.Render;

internal sealed class MenuScreen(
    ILogger<MenuScreen> logger,
    GamePathConfiguration paths,
    ViewerUiController ui)
    : IViewerScreen
{
    private readonly ILogger logger = logger;

    private string openRCT2Path = string.Empty;
    private string? configurationError;
    private bool showConfiguration;


    private void OpenConfiguration()
    {
        if (showConfiguration) return;

        var editable = paths.Saved;

        openRCT2Path = editable.OpenRCT2Path ?? string.Empty;
        configurationError = null;
        showConfiguration = true;
    }

    public void CloseWindows()
    {
        showConfiguration = false;
        ui.CloseScreenWindows(ApplyFieldOfView);
    }

    public void PrepareFrame(double deltaTime, double activeFrameTimeMilliseconds)
    {
        ui.BuildMenuUi(OpenConfiguration, ApplyShadowSettings, ApplyFieldOfView);
        if (!showConfiguration) return;

        UiMessages.ConstrainWindowToViewport();
        if (ImGui.Begin("Configuration", ref showConfiguration, ImGuiWindowFlags.AlwaysAutoResize)) {
            UiMessages.TextWrapped("The OpenRCT2 data path applies to the next park load. Set RCT1/RCT2 locations in your normal OpenRCT2 configuration; viewer-specific values are no longer used.");
            ImGui.BeginDisabled(ui.IsParkLoading);
            DrawPath("OPENRCT2_DATA", ref openRCT2Path);
            if (configurationError is not null)
                UiMessages.TextWrapped(configurationError);
            ImGui.Separator();
            if (ImGui.Button("Apply"))
                SavePaths();
            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
                showConfiguration = false;
            ImGui.EndDisabled();
        }
        ImGui.End();
    }

    private void DrawPath(string key, ref string value)
    {
        ImGui.PushID(key);
        ImGui.SetNextItemWidth(500.0f);
        ImGui.InputText(key, ref value, 32768);
        ImGui.SameLine();
        if (ImGui.Button("Browse...")) {
            try {
                var defaultPath = string.IsNullOrWhiteSpace(value) ? string.Empty : GamePathSettingsStore.ResolveDirectoryPath(value);
                if (!Directory.Exists(defaultPath))
                    defaultPath = string.Empty;
                var result = Dialog.FolderPicker(defaultPath);
                if (result.IsError)
                    throw new InvalidOperationException(result.ErrorMessage);
                if (result.IsOk)
                    value = result.Path;
            }
            catch (Exception ex) {
                logger.LogError(ex, "Failed to select {PathSetting}", key);
                configurationError = ex.Message;
            }
        }
        ImGui.PopID();
    }

    private void SavePaths()
    {
        var settings = new GamePathSettings {
            OpenRCT2Path = openRCT2Path,
        };

        try {
            paths.Save(settings);
            configurationError = null;
            showConfiguration = false;
        }
        catch (Exception ex) {
            logger.LogError(ex, "Failed to apply the OpenRCT2 data path");
            configurationError = ex.Message;
        }
    }

    private static void ApplyShadowSettings(uint resolution, float radius) { }
    private static void ApplyFieldOfView(float fieldOfView) { }

    public void Update(double deltaTime) { }
    public void BeforeRender() { }
    public void Record(CommandBuffer commandBuffer, uint imageIndex, uint currentFrame) { }
    public void DrawPresentation(CommandBuffer commandBuffer, uint currentFrame) { }
    public void FrameSubmitted() { }
    public void Resize(bool extentChanged) { }

    public void Dispose() => CloseWindows();
}
