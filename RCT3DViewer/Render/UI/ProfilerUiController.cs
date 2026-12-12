using ImGuiNET;
using Microsoft.Extensions.Logging;
using NativeFileDialogSharp;
using RCT3D.Camera;
using System.Numerics;

namespace RCT3D.Render.UI;

internal sealed class ProfilerUiController(ILogger<ProfilerUiController> logger)
{
    private static readonly string[] CascadeLabels = Enumerable.Range(1, RendererFrameSnapshot.CascadeCount)
        .Select(index => $"Cascade {index}").ToArray();

    private bool showProfiler;
    private string? exportStatus;
    private bool exportFailed;

    public bool ProfilingEnabled => showProfiler;
    public FramePerformanceStatistics? PerformanceStatistics { get; set; }
    public RendererFrameProfile? RendererProfile { get; set; }
    public ProfilerCaptureContext CaptureContext { get; set; }
    public Action<CameraViewState>? RestoreView { get; set; }

    public void ResetScreenWindows()
    {
        showProfiler = false;
        exportStatus = null;
    }

    public void DrawToggle() => ImGui.Checkbox("Performance profiler", ref showProfiler);

    public void Draw(string? loadedParkName)
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowSize(new Vector2(Math.Min(480.0f, viewport.WorkSize.X), Math.Min(400.0f, viewport.WorkSize.Y)), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Performance profiler", ref showProfiler, ImGuiWindowFlags.NoSavedSettings)) {
            var stats = PerformanceStatistics;
            var renderer = RendererProfile;
            ImGui.BeginDisabled(stats is not { Enabled: true } || renderer is not { HasCompletedFrame: true });
            if (ImGui.Button("Export snapshot..."))
                ExportSnapshot(stats!, renderer!);
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(RestoreView is null);
            if (ImGui.Button("Restore view..."))
                RestoreSnapshot(loadedParkName);
            ImGui.EndDisabled();
            if (exportStatus is not null) {
                if (exportFailed)
                    ImGui.TextWrapped(exportStatus);
                else {
                    ImGui.PushTextWrapPos();
                    ImGui.TextDisabled(exportStatus);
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
                    if (ImGui.CollapsingHeader("Audio worker")) {
                        var audio = stats?.AudioWorker;
                        ImGui.TextUnformatted(audio?.AverageMilliseconds is double average
                            ? $"Worker cycle: {average:0.00} / {audio.Value.P95Milliseconds?.ToString("0.00") ?? "collecting"} ms ({audio.Value.SampleCount} cycles)"
                            : "Worker cycle: unavailable");
                        ImGui.TextDisabled("Asynchronous wall time; not part of frame phases.");
                    }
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

    private void ExportSnapshot(FramePerformanceStatistics statistics, RendererFrameProfile renderer)
    {
        try {
            var snapshot = ProfilerSnapshotExporter.Capture(statistics, renderer, CaptureContext);
            var result = Dialog.FileSave("json", string.Empty);
            if (result.IsError) {
                exportFailed = true;
                exportStatus = $"Export failed: {result.ErrorMessage}";
                logger.LogError("Profiler export dialog failed: {Error}", result.ErrorMessage);
            }
            else if (result.IsOk) {
                File.WriteAllText(result.Path, snapshot);
                exportFailed = false;
                exportStatus = $"Exported: {result.Path}";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Text.Json.JsonException or DllNotFoundException or EntryPointNotFoundException) {
            logger.LogError(ex, "Failed to export profiler snapshot");
            exportFailed = true;
            exportStatus = $"Export failed: {ex.Message}";
        }
        finally {
            statistics.DiscardDialogTiming();
        }
    }

    private void RestoreSnapshot(string? loadedParkName)
    {
        try {
            var result = Dialog.FileOpen("json", string.Empty);
            if (result.IsError) {
                exportFailed = true;
                exportStatus = $"Restore failed: {result.ErrorMessage}";
                logger.LogError("Profiler restore dialog failed: {Error}", result.ErrorMessage);
            }
            else if (result.IsOk) {
                var saved = ProfilerViewRestore.Read(result.Path);
                RestoreView!(saved.Camera);
                var warnings = new List<string>();
                if (!string.Equals(saved.ParkName, loadedParkName, StringComparison.OrdinalIgnoreCase))
                    warnings.Add("park differs from snapshot");
                if (saved.Width != CaptureContext.Width || saved.Height != CaptureContext.Height)
                    warnings.Add("resolution differs");
                if (MathF.Abs(saved.FieldOfView - CaptureContext.FieldOfViewDegrees) > 0.001f)
                    warnings.Add("field of view differs");
                if (saved.Camera.Mode == CameraMode.Peep)
                    warnings.Add("peep view restored as detached free fly");
                exportFailed = false;
                exportStatus = warnings.Count == 0 ? "View restored." : $"View restored; {string.Join(", ", warnings)}.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Text.Json.JsonException or DllNotFoundException or EntryPointNotFoundException) {
            logger.LogError(ex, "Failed to restore profiler view");
            exportFailed = true;
            exportStatus = $"Restore failed: {ex.Message}";
        }
        finally {
            PerformanceStatistics?.DiscardDialogTiming();
        }
    }
}
