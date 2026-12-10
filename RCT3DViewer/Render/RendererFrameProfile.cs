using RCT3D.Render.Shaders;
using System.Diagnostics;
using System.Text;

namespace RCT3D.Render;

internal enum RendererWorkCategory
{
    Terrain,
    Paths,
    Tracks,
    Supports,
    Scenery,
    Vehicles,
    Peeps,
    Other,
    Count
}

internal enum SceneryProfileType
{
    Accessories,
    Vegetation,
    SmallScenery,
    Walls,
    Count
}

internal readonly record struct RendererSubmittedWork(ulong DrawCalls, ulong Instances, ulong Triangles)
{
    public static RendererSubmittedWork operator +(RendererSubmittedWork a, RendererSubmittedWork b) =>
        new(a.DrawCalls + b.DrawCalls, a.Instances + b.Instances, a.Triangles + b.Triangles);
}

/// <summary>
/// Reused, rendering-thread-only completed submission data, not GPU timings or rasterized work.
/// Read Completed only when HasCompletedFrame is true. Do not retain it across frame submissions:
/// two preallocated snapshots alternate, and Reset invalidates both. Copy individual values if needed.
/// </summary>
internal sealed class RendererFrameProfile
{
    private const int SampleCapacity = 240;
    internal const int MainSceneryTiming = 7 + RendererFrameSnapshot.CascadeCount;
    internal const int ShadowSceneryTiming = MainSceneryTiming + 1;
    internal const int ShadowCascadeSceneryTiming = ShadowSceneryTiming + 1;
    private const int SceneryTypeTimingStart = ShadowCascadeSceneryTiming + RendererFrameSnapshot.CascadeCount;
    private const int SceneryTypePassCount = 2 + RendererFrameSnapshot.CascadeCount;
    internal const int PeepUpdateTiming = SceneryTypeTimingStart + (int)SceneryProfileType.Count * SceneryTypePassCount;
    internal const int PeepDrawTiming = PeepUpdateTiming + 1;
    private const int TimingCount = PeepDrawTiming + 1;
    private const string WaitingSummary = "Waiting for completed submissions";
    private static readonly string[] CategoryLabels = ["Terrain", "Paths", "Tracks", "Supports", "Scenery", "Vehicles", "Peeps", "Other"];
    
    private readonly double[,] samples = new double[TimingCount, SampleCapacity];
    private readonly double[] scratch = new double[SampleCapacity];
    private readonly StringBuilder summaryBuilder = new(8192);

    private RendererFrameSnapshot completed = new();
    private RendererFrameSnapshot recording = new();
    private bool pending;
    private int cascade = -1;
    private SceneryProfileType? sceneryType;
    private long sequence;
    private int nextSample;
    private int sampleCount;
    private long summaryTimestamp;

    public bool Enabled { get; private set; }
    public bool HasCompletedFrame { get; private set; }
    public RendererFrameSnapshot Completed => completed;
    public string CpuSummary { get; private set; } = WaitingSummary;
    public string ShadowTimingSummary { get; private set; } = WaitingSummary;
    public string MainWorkSummary { get; private set; } = WaitingSummary;
    public string ShadowWorkSummary { get; private set; } = WaitingSummary;
    public string VisibilitySummary { get; private set; } = WaitingSummary;
    public string SceneryTypeSummary { get; private set; } = WaitingSummary;
    public string[] CascadeWorkSummaries { get; } = new string[RendererFrameSnapshot.CascadeCount];
    public string[] CascadeSceneryTypeSummaries { get; } = new string[RendererFrameSnapshot.CascadeCount];

    internal long Timestamp() => Enabled && pending ? Stopwatch.GetTimestamp() : 0;

    internal double Elapsed(long start) => Enabled && pending
        ? Stopwatch.GetElapsedTime(start).TotalMilliseconds : 0;

    /// <summary>Invalidate pending/completed data and rolling samples after an externally skipped frame or park transition.</summary>
    public void Reset()
    {
        pending = false;
        HasCompletedFrame = false;
        cascade = -1;
        sceneryType = null;
        nextSample = 0;
        sampleCount = 0;
        summaryTimestamp = 0;
        CpuSummary = WaitingSummary;
        ShadowTimingSummary = WaitingSummary;
        MainWorkSummary = WaitingSummary;
        ShadowWorkSummary = WaitingSummary;
        VisibilitySummary = WaitingSummary;
        SceneryTypeSummary = WaitingSummary;
        Array.Fill(CascadeWorkSummaries, WaitingSummary);
        Array.Fill(CascadeSceneryTypeSummaries, WaitingSummary);
        recording.Clear();
        completed.Clear();
    }

    internal void BeginFrame(bool enabled, bool shadowsEnabled)
    {
        if (Enabled != enabled || pending || (HasCompletedFrame && completed.ShadowsEnabled != shadowsEnabled)) {
            Enabled = enabled;
            Reset();
        }

        pending = enabled;
        cascade = -1;

        if (!enabled) return;

        recording.Clear();
        recording.ShadowsEnabled = shadowsEnabled;
        if (shadowsEnabled) recording.ShadowSceneryMilliseconds = 0;
    }

    internal void CaptureVisibility(ReadOnlySpan<ParkRenderRegion> regions, VisibilityQueryMetrics camera,
        ReadOnlySpan<VisibilityQueryMetrics> shadows)
    {
        if (!Enabled || !pending) return;

        recording.CameraVisibility = camera;
        recording.TotalRegions = regions.Length;

        for (var i = 0; i < shadows.Length; i++)
            recording.ShadowVisibilityValues[i] = shadows[i];

        foreach (var region in regions) {
            if (region.CameraVisible) recording.CameraVisibleRegions++;
            if (!recording.ShadowsEnabled) continue;

            for (var i = 0; i < RendererFrameSnapshot.CascadeCount; i++) {
                if ((region.ShadowVisibilityMask & (1u << i)) != 0)
                    recording.ShadowVisibleRegionValues[i]++;
            }
        }
    }

    internal void SetVisibilityTime(long start)
    {
        if (Enabled && pending) recording.VisibilityAndRangesMilliseconds = Elapsed(start);
    }

    internal void SetVehicleTime(long start)
    {
        if (Enabled && pending) recording.VehicleUpdatesMilliseconds = Elapsed(start);
    }

    internal void SetPeepUpdateTime(long start)
    {
        if (Enabled && pending) recording.PeepUpdatesMilliseconds = Elapsed(start);
    }

    internal void SetPeepDrawTime(long start)
    {
        if (Enabled && pending) recording.PeepDrawMilliseconds = Elapsed(start);
    }

    internal void AddMainGeometryTime(long start)
    {
        if (Enabled && pending) recording.MainGeometryMilliseconds += Elapsed(start);
    }

    internal void SetShadowTime(long start)
    {
        if (Enabled && pending && recording.ShadowsEnabled) recording.ShadowsMilliseconds = Elapsed(start);
    }

    internal void BeginCascade(int index)
    {
        if (Enabled && pending && recording.ShadowsEnabled) {
            cascade = index;
            recording.ShadowSceneryMillisecondsValues[index] = 0;
        }
    }

    internal void SetSceneryTime(long start)
    {
        if (!Enabled || !pending) return;

        if (cascade < 0) {
            recording.MainSceneryMilliseconds = Elapsed(start);
        }
        else {
            var elapsed = Elapsed(start);
            recording.ShadowSceneryMillisecondsValues[cascade] = elapsed;
            recording.ShadowSceneryMilliseconds += elapsed;
        }
    }

    internal long BeginSceneryType(SceneryProfileType type)
    {
        if (!Enabled || !pending) return 0;

        sceneryType = type;
        return Stopwatch.GetTimestamp();
    }

    internal void EndSceneryType(long start)
    {
        if (!Enabled || !pending || sceneryType is not { } type) return;
        recording.SceneryTypes[cascade + 1, (int)type].Milliseconds += Elapsed(start);
        sceneryType = null;
    }

    internal void CountSceneryBindings(ModelGraphicsResources resources)
    {
        if (!Enabled || !pending) return;

        var bindings = cascade < 0 ? recording.MainSceneryBindings : recording.ShadowSceneryBindings[cascade];
        bindings.Record(resources);

        if (sceneryType is { } type)
            recording.SceneryTypes[cascade + 1, (int)type].BindingGroups++;
    }

    internal void CountVegetationBinding(object resource)
    {
        if (!Enabled || !pending) return;

        var bindings = cascade < 0 ? recording.MainSceneryBindings : recording.ShadowSceneryBindings[cascade];
        bindings.RecordShared(resource);

        if (sceneryType is { } type)
            recording.SceneryTypes[cascade + 1, (int)type].BindingGroups++;
    }

    internal void SetScenerySubmissionMode(bool indirect)
    {
        if (Enabled && pending) recording.SceneryIndirect = indirect;
    }

    internal void CountSceneryApiCommands(uint count)
    {
        if (!Enabled || !pending || sceneryType is not { } type || type == SceneryProfileType.Vegetation) return;
        recording.SceneryTypes[cascade + 1, (int)type].ApiCommands += count;
    }

    internal void CountVegetationMaterials(ReadOnlySpan<uint> materials)
    {
        if (!Enabled || !pending) return;

        var bindings = cascade < 0 ? recording.MainSceneryBindings : recording.ShadowSceneryBindings[cascade];
        bindings.AddMaterials(materials);
    }

    internal void SetVegetationSubmission(uint apiCommands)
    {
        if (!Enabled || !pending) return;

        if (cascade < 0) recording.MainVegetationApiCommands = apiCommands;
        else recording.ShadowVegetationApiCommands[cascade] = apiCommands;
    }

    internal void EndCascade(long start)
    {
        if (cascade < 0) return;

        recording.ShadowCascadeMillisecondsValues[cascade] = Elapsed(start);
        cascade = -1;
    }

    internal void EndRecording(long start)
    {
        if (!Enabled || !pending) return;

        recording.RecordingMilliseconds = Elapsed(start);
        recording.OtherRecordingMilliseconds = Math.Max(0, recording.RecordingMilliseconds
            - recording.VisibilityAndRangesMilliseconds - recording.VehicleUpdatesMilliseconds - recording.PeepUpdatesMilliseconds
            - recording.MainGeometryMilliseconds
            - (recording.ShadowsEnabled ? recording.ShadowsMilliseconds : 0));
    }

    internal void SetPresentationTime(long start)
    {
        if (Enabled && pending) recording.PresentationMilliseconds = Elapsed(start);
    }

    internal void SetTerrainSubmission(uint apiCommands, bool indirect)
    {
        if (!Enabled || !pending) return;

        recording.TerrainApiCommands = apiCommands;
        recording.TerrainIndirect = indirect;
    }

    internal void SetShadowTerrainSubmission(int cascadeIndex, uint apiCommands, bool indirect)
    {
        if (!Enabled || !pending) return;

        recording.ShadowTerrainApiCommandsValues[cascadeIndex] = apiCommands;
        recording.ShadowTerrainIndirectValues[cascadeIndex] = indirect;
    }

    internal void CountDraw(RendererWorkCategory category, uint elementCount, uint instances = 1, bool triangleList = true)
    {
        if (!Enabled || !pending) return;

        var work = new RendererSubmittedWork(1, instances, triangleList ? (ulong)(elementCount / 3) * instances : 0);

        if (category == RendererWorkCategory.Scenery && sceneryType is { } type)
            recording.SceneryTypes[cascade + 1, (int)type].Work += work;

        if (cascade >= 0) {
            recording.ShadowWorkValues[cascade * (int)RendererWorkCategory.Count + (int)category] += work;
            recording.ShadowTotalValues[cascade] += work;
            recording.ShadowTotal += work;
        }
        else {
            recording.MainWorkValues[(int)category] += work;
            recording.MainTotal += work;
        }
    }

    internal void CompleteFrame(bool enabled)
    {
        if (!enabled) {
            if (Enabled) {
                Enabled = false;
                Reset();
            }

            return;
        }

        if (!Enabled || !pending) return;

        recording.Sequence = ++sequence;
        (completed, recording) = (recording, completed);
        HasCompletedFrame = true;
        pending = false;
        StoreCompletedSample();

        var now = Stopwatch.GetTimestamp();
        if (summaryTimestamp != 0 && Stopwatch.GetElapsedTime(summaryTimestamp, now).TotalSeconds < 0.5) return;

        summaryTimestamp = now;
        RefreshSummary();
    }

    private void StoreCompletedSample()
    {
        samples[0, nextSample] = completed.RecordingMilliseconds;
        samples[1, nextSample] = completed.VisibilityAndRangesMilliseconds;
        samples[2, nextSample] = completed.VehicleUpdatesMilliseconds;
        samples[3, nextSample] = completed.MainGeometryMilliseconds;
        samples[4, nextSample] = completed.ShadowsMilliseconds;
        samples[5, nextSample] = completed.OtherRecordingMilliseconds;
        samples[6, nextSample] = completed.PresentationMilliseconds;
        samples[MainSceneryTiming, nextSample] = completed.MainSceneryMilliseconds;
        samples[ShadowSceneryTiming, nextSample] = completed.ShadowSceneryMilliseconds;
        samples[PeepUpdateTiming, nextSample] = completed.PeepUpdatesMilliseconds;
        samples[PeepDrawTiming, nextSample] = completed.PeepDrawMilliseconds;

        for (var i = 0; i < RendererFrameSnapshot.CascadeCount; i++) {
            samples[7 + i, nextSample] = completed.ShadowCascadeMilliseconds[i];
            samples[ShadowCascadeSceneryTiming + i, nextSample] = completed.ShadowCascadeSceneryMilliseconds[i];
        }

        for (var type = 0; type < (int)SceneryProfileType.Count; type++) {
            samples[SceneryTypeTiming((SceneryProfileType)type, 0), nextSample] = completed.SceneryTypes[0, type].Milliseconds;
            var shadowTotal = 0.0;

            for (var i = 0; i < RendererFrameSnapshot.CascadeCount; i++) {
                var value = completed.ShadowsEnabled ? completed.SceneryTypes[i + 1, type].Milliseconds : double.NaN;
                samples[SceneryTypeTiming((SceneryProfileType)type, i + 2), nextSample] = value;
                shadowTotal += value;
            }

            samples[SceneryTypeTiming((SceneryProfileType)type, 1), nextSample] = shadowTotal;
        }

        nextSample = (nextSample + 1) % SampleCapacity;
        sampleCount = Math.Min(sampleCount + 1, SampleCapacity);
    }

    private void RefreshSummary()
    {
        var text = summaryBuilder.Clear();
        AppendTiming(0, "Renderer record");
        AppendTiming(1, "  Visibility + ranges");
        AppendTiming(2, "  Vehicle updates");
        AppendTiming(PeepUpdateTiming, "  Peep updates");
        AppendTiming(3, "  Main geometry");
        AppendTiming(MainSceneryTiming, "    Scenery");
        AppendTiming(PeepDrawTiming, "    Peep draw recording");
        AppendTiming(4, "  Shadows");
        AppendTiming(ShadowSceneryTiming, "    Scenery (all cascades)");
        AppendTiming(5, "  Other recording");
        AppendTiming(6, "Presentation draw recording");
        CpuSummary = text.ToString();

        text.Clear();
        for (var i = 0; i < RendererFrameSnapshot.CascadeCount; i++) {
            text.Append("Cascade ").Append(i + 1).Append(": ");
            AppendTimingValues(7 + i);
            text.Append("  Scenery: ");
            AppendTimingValues(ShadowCascadeSceneryTiming + i);
        }
        ShadowTimingSummary = text.ToString();

        text.Clear();
        text.Append("Terrain API commands: ").Append(completed.TerrainApiCommands)
            .AppendLine(completed.TerrainIndirect ? " (indirect)" : " (direct)");

        if (completed.MainVegetationApiCommands is uint mainVegetationCommands)
            text.Append("Vegetation indirect API commands: ").AppendLine(mainVegetationCommands.ToString());

        AppendSceneryBindings(completed.MainSceneryBindings);
        AppendWork("Total logical draws", completed.MainTotal, completed.MainWork);
        MainWorkSummary = text.ToString();

        text.Clear();
        text.Append("Total: ");
        AppendWorkValues(completed.ShadowTotal);
        ShadowWorkSummary = completed.ShadowsEnabled ? text.ToString() : "Shadows disabled";

        text.Clear();
        text.Append("Camera regions: ").Append(completed.CameraVisibleRegions).Append('/').Append(completed.TotalRegions);
        AppendVisibility(completed.CameraVisibility);

        if (completed.ShadowsEnabled) {
            for (var i = 0; i < RendererFrameSnapshot.CascadeCount; i++) {
                text.Append("Shadow ").Append(i + 1).Append(" regions: ").Append(completed.ShadowVisibleRegions[i]).Append('/').Append(completed.TotalRegions);
                AppendVisibility(completed.ShadowVisibility[i]);
            }
        }

        VisibilitySummary = text.ToString();

        for (var i = 0; i < RendererFrameSnapshot.CascadeCount; i++) {
            text.Clear();
            text.Append("Terrain API commands: ").Append(completed.ShadowTerrainApiCommands[i])
                .AppendLine(completed.ShadowTerrainIndirect[i] ? " (indirect)" : " (direct)");

            if (completed.ShadowVegetationApiCommands[i] is uint vegetationCommands)
                text.Append("Vegetation indirect API commands: ").AppendLine(vegetationCommands.ToString());

            AppendSceneryBindings(completed.ShadowSceneryBindings[i]);
            AppendWork("Total", completed.ShadowTotals[i], completed.ShadowWorkValues.AsSpan(i * (int)RendererWorkCategory.Count, (int)RendererWorkCategory.Count));
            CascadeWorkSummaries[i] = text.ToString();
        }

        text.Clear();
        AppendSceneryTypes(0, "Main");
        if (completed.ShadowsEnabled) AppendSceneryTypes(1, "Shadows total");
        else text.AppendLine("Shadows disabled");
        SceneryTypeSummary = text.ToString();

        for (var i = 0; i < RendererFrameSnapshot.CascadeCount; i++) {
            text.Clear();
            AppendSceneryTypes(i + 2, $"Cascade {i + 1}");
            CascadeSceneryTypeSummaries[i] = text.ToString();
        }
    }

    private void AppendSceneryTypes(int pass, string label)
    {
        summaryBuilder.AppendLine(label);
        for (var i = 0; i < (int)SceneryProfileType.Count; i++) {
            var type = (SceneryProfileType)i;
            var sample = completed.GetSceneryTypeSample(type, pass);
            summaryBuilder.Append("  ").Append(type).Append(" (ms avg / p95): ");
            AppendTimingValues(SceneryTypeTiming(type, pass));
            summaryBuilder.Append("    draws / instances / triangles / binds: ");
            AppendWorkValues(sample.Work);
            summaryBuilder.Append(" / ").Append(sample.BindingGroups).AppendLine();
            if (type != SceneryProfileType.Vegetation)
                summaryBuilder.Append("    API commands: ").Append(sample.ApiCommands)
                    .AppendLine(completed.SceneryIndirect ? " (indirect)" : " (direct)");
        }
    }

    internal static int SceneryTypeTiming(SceneryProfileType type, int pass) =>
        SceneryTypeTimingStart + (int)type * SceneryTypePassCount + pass;

    private void AppendTiming(int metric, string label)
    {
        summaryBuilder.Append(label).Append(": ");
        AppendTimingValues(metric);
    }

    public TimingStatistics GetTimingStatistics(int metric)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(metric);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(metric, TimingCount);

        var count = 0;
        var sum = 0.0;
        for (var i = 0; i < sampleCount; i++) {
            var value = samples[metric, i];
            if (!double.IsFinite(value)) continue;
            scratch[count++] = value;
            sum += value;
        }

        if (count == 0) return new TimingStatistics(0, null, null);

        double? percentile = null;
        if (count >= 20) {
            Array.Sort(scratch, 0, count);
            percentile = scratch[(int)Math.Ceiling(count * 0.95) - 1];
        }

        return new TimingStatistics(count, sum / count, percentile);
    }

    private void AppendTimingValues(int metric)
    {
        var statistics = GetTimingStatistics(metric);
        if (statistics.AverageMilliseconds is not double average) {
            summaryBuilder.AppendLine("unavailable");
            return;
        }

        summaryBuilder.Append(average.ToString("0.00"));
        summaryBuilder.Append(" / ").Append(statistics.P95Milliseconds?.ToString("0.00") ?? "collecting").AppendLine();
    }

    private void AppendSceneryBindings(SceneryBindingStatistics bindings) =>
        summaryBuilder.Append("Scenery binds / resources / material slots: ")
            .Append(bindings.BindingGroups).Append(" / ").Append(bindings.ModelCount).Append(" / ")
            .Append(bindings.MaterialSlotCount).AppendLine();

    private void AppendWork(string label, RendererSubmittedWork total, ReadOnlySpan<RendererSubmittedWork> categories)
    {
        summaryBuilder.Append(label).Append(": ");
        AppendWorkValues(total);
        summaryBuilder.AppendLine();
        for (var i = 0; i < categories.Length; i++) {
            summaryBuilder.Append("  ").Append(CategoryLabels[i]).Append(": ");
            AppendWorkValues(categories[i]);
            summaryBuilder.AppendLine();
        }
    }

    private void AppendWorkValues(RendererSubmittedWork work) =>
        summaryBuilder.Append(work.DrawCalls).Append(" / ").Append(work.Instances).Append(" / ").Append(work.Triangles);

    private void AppendVisibility(VisibilityQueryMetrics metrics) =>
        summaryBuilder.Append(" (node/leaf/plane tests ").Append(metrics.NodeTests).Append('/')
            .Append(metrics.LeafTests).Append('/').Append(metrics.PlaneTests)
            .Append(", accepted/rejected subtrees ").Append(metrics.AcceptedSubtrees).Append('/')
            .Append(metrics.RejectedSubtrees).AppendLine(")");
}

internal struct SceneryTypeSample
{
    public double Milliseconds;
    public RendererSubmittedWork Work;
    public int BindingGroups;
    public uint ApiCommands;
}

internal sealed class SceneryBindingStatistics
{
    private readonly HashSet<object> models = [];
    private readonly HashSet<uint> materialSlots = [];

    public int BindingGroups { get; private set; }
    public int ModelCount => models.Count;
    public int MaterialSlotCount => materialSlots.Count;

    internal void Record(ModelGraphicsResources resources)
    {
        BindingGroups++;
        models.Add(resources);
        materialSlots.Add(resources.BaseTextureIndex);
    }

    internal void RecordShared(object resource)
    {
        BindingGroups++;
        models.Add(resource);
    }

    internal void AddMaterials(ReadOnlySpan<uint> materials)
    {
        foreach (var material in materials) materialSlots.Add(material);
    }

    internal void Clear()
    {
        BindingGroups = 0;
        models.Clear();
        materialSlots.Clear();
    }
}

/// <summary>
/// CPU wall-clock milliseconds. Visibility/ranges, vehicles, peep updates, main geometry, shadows and other
/// partition Recording; cascades are nested inside Shadows. Peep draw recording is nested in main geometry.
/// Main geometry includes opaque and water recording (including water sorting). Presentation only times final draw recording,
/// not swapchain presentation. Disabled shadows and unrecorded presentation use NaN; shadow work is zero.
/// Main work includes final presentation; Other contains water, ride entrances and debug lines.
/// Path structures are Paths, path/ride supports and railings are Supports, accessories are Scenery.
/// Counts include each cascade independently. Instances count submitted instances per draw, not unique objects.
/// </summary>
internal sealed class RendererFrameSnapshot
{
    public const int CascadeCount = (int)ShadowRenderTargets.CascadeCount;
    internal readonly RendererSubmittedWork[] MainWorkValues = new RendererSubmittedWork[(int)RendererWorkCategory.Count];
    internal readonly RendererSubmittedWork[] ShadowWorkValues = new RendererSubmittedWork[CascadeCount * (int)RendererWorkCategory.Count];
    internal readonly RendererSubmittedWork[] ShadowTotalValues = new RendererSubmittedWork[CascadeCount];
    internal readonly SceneryTypeSample[,] SceneryTypes = new SceneryTypeSample[1 + CascadeCount, (int)SceneryProfileType.Count];
    internal readonly double[] ShadowCascadeMillisecondsValues = new double[CascadeCount];
    internal readonly double[] ShadowSceneryMillisecondsValues = new double[CascadeCount];
    internal readonly SceneryBindingStatistics MainSceneryBindings = new();
    internal readonly SceneryBindingStatistics[] ShadowSceneryBindings = Enumerable.Range(0, CascadeCount).Select(_ => new SceneryBindingStatistics()).ToArray();
    internal readonly VisibilityQueryMetrics[] ShadowVisibilityValues = new VisibilityQueryMetrics[CascadeCount];
    internal readonly int[] ShadowVisibleRegionValues = new int[CascadeCount];
    internal readonly uint[] ShadowTerrainApiCommandsValues = new uint[CascadeCount];
    internal readonly bool[] ShadowTerrainIndirectValues = new bool[CascadeCount];
    internal readonly uint?[] ShadowVegetationApiCommands = new uint?[CascadeCount];

    public long Sequence { get; internal set; }
    public bool ShadowsEnabled { get; internal set; }
    public uint TerrainApiCommands { get; internal set; }
    public bool TerrainIndirect { get; internal set; }
    public bool SceneryIndirect { get; internal set; }
    public uint? MainVegetationApiCommands { get; internal set; }
    public double RecordingMilliseconds { get; internal set; }
    public double VisibilityAndRangesMilliseconds { get; internal set; }
    public double VehicleUpdatesMilliseconds { get; internal set; }
    public double PeepUpdatesMilliseconds { get; internal set; }
    public double PeepDrawMilliseconds { get; internal set; }
    public double MainGeometryMilliseconds { get; internal set; }
    public double MainSceneryMilliseconds { get; internal set; }
    public double ShadowsMilliseconds { get; internal set; }
    public double ShadowSceneryMilliseconds { get; internal set; }
    public double OtherRecordingMilliseconds { get; internal set; }
    public double PresentationMilliseconds { get; internal set; }
    public RendererSubmittedWork MainTotal { get; internal set; }
    public RendererSubmittedWork ShadowTotal { get; internal set; }
    public VisibilityQueryMetrics CameraVisibility { get; internal set; }
    public int CameraVisibleRegions { get; internal set; }
    public int TotalRegions { get; internal set; }
    public ReadOnlySpan<RendererSubmittedWork> MainWork => MainWorkValues;
    public ReadOnlySpan<RendererSubmittedWork> ShadowTotals => ShadowTotalValues;
    public ReadOnlySpan<double> ShadowCascadeMilliseconds => ShadowCascadeMillisecondsValues;
    public ReadOnlySpan<double> ShadowCascadeSceneryMilliseconds => ShadowSceneryMillisecondsValues;
    public ReadOnlySpan<VisibilityQueryMetrics> ShadowVisibility => ShadowVisibilityValues;
    public ReadOnlySpan<int> ShadowVisibleRegions => ShadowVisibleRegionValues;
    public ReadOnlySpan<uint> ShadowTerrainApiCommands => ShadowTerrainApiCommandsValues;
    public ReadOnlySpan<bool> ShadowTerrainIndirect => ShadowTerrainIndirectValues;

    internal SceneryTypeSample GetSceneryTypeSample(SceneryProfileType type, int pass)
    {
        if (pass == 0) return SceneryTypes[0, (int)type];
        if (pass != 1) return SceneryTypes[pass - 1, (int)type];
        var total = new SceneryTypeSample();

        for (var i = 1; i <= CascadeCount; i++) {
            var sample = SceneryTypes[i, (int)type];
            total.Milliseconds += sample.Milliseconds;
            total.Work += sample.Work;
            total.BindingGroups += sample.BindingGroups;
            total.ApiCommands += sample.ApiCommands;
        }

        return total;
    }

    public RendererSubmittedWork GetShadowWork(int cascade, RendererWorkCategory category)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cascade);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(cascade, CascadeCount);
        ArgumentOutOfRangeException.ThrowIfNegative((int)category);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((int)category, (int)RendererWorkCategory.Count);

        return ShadowWorkValues[cascade * (int)RendererWorkCategory.Count + (int)category];
    }

    internal void Clear()
    {
        Sequence = 0;
        ShadowsEnabled = false;
        TerrainApiCommands = 0;
        TerrainIndirect = false;
        SceneryIndirect = false;
        MainVegetationApiCommands = null;
        RecordingMilliseconds = double.NaN;
        VisibilityAndRangesMilliseconds = 0;
        VehicleUpdatesMilliseconds = 0;
        PeepUpdatesMilliseconds = 0;
        PeepDrawMilliseconds = 0;
        MainGeometryMilliseconds = 0;
        MainSceneryMilliseconds = 0;
        ShadowsMilliseconds = double.NaN;
        ShadowSceneryMilliseconds = double.NaN;
        OtherRecordingMilliseconds = double.NaN;
        PresentationMilliseconds = double.NaN;
        MainTotal = default;
        ShadowTotal = default;
        CameraVisibility = default;
        CameraVisibleRegions = 0;
        TotalRegions = 0;

        Array.Clear(MainWorkValues);
        Array.Clear(ShadowWorkValues);
        Array.Clear(ShadowTotalValues);
        Array.Clear(SceneryTypes);
        Array.Clear(ShadowVisibilityValues);
        Array.Clear(ShadowVisibleRegionValues);
        Array.Clear(ShadowTerrainApiCommandsValues);
        Array.Clear(ShadowTerrainIndirectValues);
        Array.Clear(ShadowVegetationApiCommands);
        Array.Fill(ShadowCascadeMillisecondsValues, double.NaN);
        Array.Fill(ShadowSceneryMillisecondsValues, double.NaN);
        MainSceneryBindings.Clear();

        foreach (var bindings in ShadowSceneryBindings)
            bindings.Clear();
    }
}
