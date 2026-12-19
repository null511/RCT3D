using RCT3D.Camera;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RCT3D.Render;

internal readonly record struct ProfilerCaptureContext(
    string? ParkName, uint Width, uint Height, string PresentMode, Vector3 CameraPosition,
    string CameraMode, CameraViewState CameraView, float FieldOfViewDegrees, bool? SimulationPaused, bool TaaEnabled, bool WireframeEnabled,
    bool ShadowsEnabled, uint ShadowResolution, float ShadowRadius,
    float RidesDistance, float RideVehiclesDistance, float SupportsDistance, float SceneryDistance, float PeepsDistance, bool ShowPeeps);

internal static class ProfilerSnapshotExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new() {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string Capture(FramePerformanceStatistics statistics, RendererFrameProfile renderer, ProfilerCaptureContext context)
    {
        var frameTimings = new Dictionary<string, TimingStatistics>();
        foreach (var metric in Enum.GetValues<FramePerformanceMetric>()) {
            if (metric != FramePerformanceMetric.Count)
                frameTimings.Add(metric.ToString(), statistics.GetStatistics(metric));
        }

        var timingNames = new[] { "recording", "visibilityAndRanges", "vehicleUpdates", "mainGeometry", "shadows", "otherRecording", "presentationDrawRecording" };
        var rendererTimings = new Dictionary<string, TimingStatistics>();
        for (var i = 0; i < timingNames.Length; i++)
            rendererTimings.Add(timingNames[i], renderer.GetTimingStatistics(i));
        rendererTimings.Add("mainScenery", renderer.GetTimingStatistics(RendererFrameProfile.MainSceneryTiming));
        rendererTimings.Add("shadowScenery", renderer.GetTimingStatistics(RendererFrameProfile.ShadowSceneryTiming));
        rendererTimings.Add("peepUpdates", renderer.GetTimingStatistics(RendererFrameProfile.PeepUpdateTiming));
        rendererTimings.Add("peepDrawRecording", renderer.GetTimingStatistics(RendererFrameProfile.PeepDrawTiming));
        var cascadeTimings = new TimingStatistics[RendererFrameSnapshot.CascadeCount];
        var cascadeSceneryTimings = new TimingStatistics[RendererFrameSnapshot.CascadeCount];
        for (var i = 0; i < cascadeTimings.Length; i++) {
            cascadeTimings[i] = renderer.GetTimingStatistics(7 + i);
            cascadeSceneryTimings[i] = renderer.GetTimingStatistics(RendererFrameProfile.ShadowCascadeSceneryTiming + i);
        }

        var sceneryBreakdown = new Dictionary<string, object>();
        foreach (var type in Enum.GetValues<SceneryProfileType>()) {
            if (type == SceneryProfileType.Count) continue;
            var typeCascades = new object[RendererFrameSnapshot.CascadeCount];
            for (var i = 0; i < typeCascades.Length; i++)
                typeCascades[i] = CaptureSceneryType(renderer, type, i + 2);
            sceneryBreakdown.Add(type.ToString(), new {
                Main = CaptureSceneryType(renderer, type, 0),
                Shadows = CaptureSceneryType(renderer, type, 1),
                Cascades = typeCascades
            });
        }

        object? latestSubmission = null;
        if (renderer.HasCompletedFrame) {
            var frame = renderer.Completed;
            var mainCategories = new Dictionary<string, RendererSubmittedWork>();
            foreach (var category in Enum.GetValues<RendererWorkCategory>()) {
                if (category != RendererWorkCategory.Count)
                    mainCategories.Add(category.ToString(), frame.MainWork[(int)category]);
            }
            var cascades = new object[RendererFrameSnapshot.CascadeCount];
            for (var i = 0; i < cascades.Length; i++) {
                var categories = new Dictionary<string, RendererSubmittedWork>();
                foreach (var category in Enum.GetValues<RendererWorkCategory>()) {
                    if (category != RendererWorkCategory.Count)
                        categories.Add(category.ToString(), frame.GetShadowWork(i, category));
                }
                cascades[i] = new {
                    Cascade = i + 1,
                    Timing = cascadeTimings[i],
                    SceneryTiming = cascadeSceneryTimings[i],
                    SceneryBindings = frame.ShadowsEnabled ? CaptureSceneryBindings(frame.ShadowSceneryBindings[i]) : null,
                    VegetationIndirectApiCommands = frame.ShadowsEnabled ? frame.ShadowVegetationApiCommands[i] : null,
                    VisibleRegions = frame.ShadowsEnabled ? (int?)frame.ShadowVisibleRegions[i] : null,
                    Visibility = frame.ShadowsEnabled ? CaptureVisibility(frame.ShadowVisibility[i]) : null,
                    Total = frame.ShadowTotals[i],
                    TerrainSubmission = frame.ShadowsEnabled
                        ? new { ApiCommands = frame.ShadowTerrainApiCommands[i], Indirect = frame.ShadowTerrainIndirect[i] }
                        : null,
                    Categories = categories
                };
            }
            latestSubmission = new {
                frame.Sequence,
                frame.ShadowsEnabled,
                frame.TotalRegions,
                frame.CameraVisibleRegions,
                CameraVisibility = CaptureVisibility(frame.CameraVisibility),
                Main = new {
                    Total = frame.MainTotal, Categories = mainCategories,
                    SceneryBindings = CaptureSceneryBindings(frame.MainSceneryBindings),
                    VegetationIndirectApiCommands = frame.MainVegetationApiCommands,
                    TerrainSubmission = new { ApiCommands = frame.TerrainApiCommands, Indirect = frame.TerrainIndirect }
                },
                Shadows = new { Total = frame.ShadowTotal, Cascades = cascades }
            };
        }

        var rotation = context.CameraView.BaseRotation;
        var snapshot = new {
            SchemaVersion = 2,
            CapturedUtc = DateTimeOffset.UtcNow,
            Context = new {
                context.ParkName,
                Resolution = new { context.Width, context.Height },
                context.PresentMode,
                CameraPosition = new { context.CameraPosition.X, context.CameraPosition.Y, context.CameraPosition.Z },
                context.CameraMode,
                CameraView = new {
                    Mode = context.CameraView.Mode.ToString(),
                    Position = new { context.CameraView.Position.X, context.CameraView.Position.Y, context.CameraView.Position.Z },
                    context.CameraView.Yaw,
                    context.CameraView.Pitch,
                    BaseRotation = new[] { rotation.M11, rotation.M12, rotation.M13, rotation.M21, rotation.M22, rotation.M23, rotation.M31, rotation.M32, rotation.M33 },
                    OrbitTarget = new { context.CameraView.OrbitTarget.X, context.CameraView.OrbitTarget.Y, context.CameraView.OrbitTarget.Z },
                    context.CameraView.OrbitDistance,
                    context.FieldOfViewDegrees
                },
                context.SimulationPaused,
                context.TaaEnabled,
                context.WireframeEnabled,
                context.ShadowsEnabled,
                context.ShadowResolution,
                context.ShadowRadius,
                context.ShowPeeps,
                RenderDistanceWorldUnits = new { Rides = context.RidesDistance, RideVehicles = context.RideVehiclesDistance, Supports = context.SupportsDistance, Scenery = context.SceneryDistance, Peeps = context.PeepsDistance }
            },
            Notes = new[] {
                "Timings are milliseconds, averaged over up to 240 samples; p95 requires 20 samples.",
                "CPU active excludes fence, acquire and present waits and excludes before-render work.",
                "Audio handoff is render-thread elapsed time nested in before-render; audio worker cycles are asynchronous wall times including processing and stream servicing, not per-frame CPU time or additive to frame phases.",
                "Renderer timing breakdowns are nested in command recording; presentation draw recording is separate.",
                "Peep updates measure render-thread instance preparation and upload, not simulation-thread snapshot or asset preparation; peep draw recording is nested within main geometry and is not GPU time.",
                "Scenery timings include profiling counters and are nested within main geometry or shadow cascade timings; shadow scenery is the sum of cascade scenery timings per frame.",
                "Scenery type timings include profiling overhead, exclude surrounding traversal and may not sum to aggregate scenery timing. Vegetation combines shared indirect and direct fallback trees. Shadow type totals are summed per frame; empty cascades contribute zero and disabled shadows have no timing samples.",
                "Scenery binding groups each issue a pipeline, vertex-buffer and index-buffer bind; model groups push a material, while shared vegetation selects materials per instance. Direct shadow model groups may have no visible draws. Model count is bound resource count, not vegetation type count; material slots are texture-heap indices, not necessarily unique material contents.",
                "GPU timestamps are delayed and measure submitted GPU work, not presentation pacing.",
                "Work and visibility counts are from the most recent completed submission, not averages; draws exclude UI and compute.",
                "Draw counts are logical draws; terrain, shared vegetation, accessories and boundary fences report API command counts separately. A null vegetation command count means the shared path is inactive."
            },
            GpuStatus = statistics.GpuStatus,
            FrameTimings = frameTimings,
            Audio = new { WorkerCycle = statistics.AudioWorker },
            RendererTimings = rendererTimings,
            ShadowCascadeTimings = cascadeTimings,
            SceneryBreakdown = sceneryBreakdown,
            LatestSubmission = latestSubmission
        };
        return JsonSerializer.Serialize(snapshot, JsonOptions);
    }

    private static object CaptureSceneryType(RendererFrameProfile renderer, SceneryProfileType type, int pass)
    {
        SceneryTypeSample? sample = renderer.HasCompletedFrame && (pass == 0 || renderer.Completed.ShadowsEnabled)
            ? renderer.Completed.GetSceneryTypeSample(type, pass) : null;
        return new {
            Timing = renderer.GetTimingStatistics(RendererFrameProfile.SceneryTypeTiming(type, pass)),
            LatestSubmission = sample is { } value ? new {
                value.Work,
                value.BindingGroups,
                Submission = type != SceneryProfileType.Vegetation
                    ? new { value.ApiCommands, Indirect = renderer.Completed.SceneryIndirect } : null
            } : null
        };
    }

    private static object CaptureSceneryBindings(SceneryBindingStatistics bindings) => new {
        bindings.BindingGroups,
        bindings.ModelCount,
        bindings.MaterialSlotCount
    };

    private static object CaptureVisibility(VisibilityQueryMetrics metrics) => new {
        metrics.NodeTests,
        metrics.LeafTests,
        metrics.PlaneTests,
        metrics.AcceptedSubtrees,
        metrics.RejectedSubtrees
    };
}
