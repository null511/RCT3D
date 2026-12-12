using System.Text;

namespace RCT3D.Render;

internal enum FramePerformanceMetric
{
    FrameInterval,
    CpuActive,
    BeforeRender,
    AudioHandoff,
    UiPreparation,
    CommandRecording,
    Submission,
    FenceWait,
    ImageAcquire,
    Present,
    GpuFrame,
    Count
}

internal readonly record struct TimingStatistics(int SampleCount, double? AverageMilliseconds, double? P95Milliseconds);

internal sealed class FramePerformanceStatistics
{
    private const int Capacity = 240;
    private const int MinimumPercentileSamples = 20;
    private readonly double[,] samples = new double[(int)FramePerformanceMetric.Count, Capacity];
    private readonly double[] current = new double[(int)FramePerformanceMetric.Count];
    private readonly double[] scratch = new double[Capacity];
    private int next;
    private int count;
    private double refreshSeconds;
    private bool discardCurrentFrame;
    private bool discardNextInterval;

    public bool Enabled { get; private set; }
    public int Generation { get; private set; }
    public string Overview { get; private set; } = "Waiting for completed frames";
    public string CpuPhases { get; private set; } = "Waiting for completed frames";
    public string Waits { get; private set; } = "Waiting for completed frames";
    public string GpuStatus { get; set; } = "waiting for GPU timestamps";
    public TimingStatistics AudioWorker { get; set; }

    public void SetEnabled(bool enabled)
    {
        if (Enabled == enabled) return;
        Enabled = enabled;
        Reset();
    }

    public void Reset()
    {
        Generation++;
        next = 0;
        count = 0;
        refreshSeconds = 0;
        Overview = "Waiting for completed frames";
        CpuPhases = "Waiting for completed frames";
        Waits = "Waiting for completed frames";
        GpuStatus = "waiting for GPU timestamps";
        AudioWorker = new TimingStatistics(0, null, null);
        discardCurrentFrame = false;
        discardNextInterval = false;
        Array.Fill(current, double.NaN);
    }

    public void DiscardDialogTiming()
    {
        discardCurrentFrame = true;
        discardNextInterval = true;
    }

    public void BeginFrame(double deltaTime)
    {
        if (!Enabled) return;
        Array.Fill(current, double.NaN);
        if (!discardNextInterval && deltaTime > 0 && double.IsFinite(deltaTime))
            current[(int)FramePerformanceMetric.FrameInterval] = deltaTime * 1000.0;
        discardNextInterval = false;
    }

    public void Set(FramePerformanceMetric metric, double milliseconds)
    {
        if (Enabled)
            current[(int)metric] = milliseconds;
    }

    public void CompleteFrame(double deltaTime)
    {
        if (!Enabled) return;
        if (discardCurrentFrame) {
            discardCurrentFrame = false;
            return;
        }
        for (var i = 0; i < current.Length; i++)
            samples[i, next] = current[i];
        next = (next + 1) % Capacity;
        count = Math.Min(count + 1, Capacity);
        refreshSeconds += Math.Max(deltaTime, 0);
        if (refreshSeconds < 0.5) return;
        refreshSeconds = 0;

        var text = new StringBuilder();
        Append(text, FramePerformanceMetric.FrameInterval, "Frame interval");
        Append(text, FramePerformanceMetric.CpuActive, "CPU active");
        Append(text, FramePerformanceMetric.GpuFrame, "GPU frame (delayed)");
        if (GpuStatus != "available")
            text.Append("GPU: ").Append(GpuStatus);
        Overview = text.ToString();

        text.Clear();
        Append(text, FramePerformanceMetric.BeforeRender, "Before render");
        Append(text, FramePerformanceMetric.AudioHandoff, "  Audio handoff");
        Append(text, FramePerformanceMetric.UiPreparation, "UI preparation");
        Append(text, FramePerformanceMetric.CommandRecording, "Command recording");
        Append(text, FramePerformanceMetric.Submission, "Submit + callback");
        CpuPhases = text.ToString();

        text.Clear();
        Append(text, FramePerformanceMetric.FenceWait, "Fence wait");
        Append(text, FramePerformanceMetric.ImageAcquire, "Image acquire");
        Append(text, FramePerformanceMetric.Present, "Present");
        Waits = text.ToString();
    }

    public TimingStatistics GetStatistics(FramePerformanceMetric metric)
    {
        var length = 0;
        var sum = 0.0;
        for (var i = 0; i < count; i++) {
            var value = samples[(int)metric, i];
            if (!double.IsFinite(value)) continue;
            scratch[length++] = value;
            sum += value;
        }
        if (length == 0) return new TimingStatistics(0, null, null);
        double? percentile = null;
        if (length >= MinimumPercentileSamples) {
            Array.Sort(scratch, 0, length);
            percentile = scratch[(int)Math.Ceiling(length * 0.95) - 1];
        }
        return new TimingStatistics(length, sum / length, percentile);
    }

    private void Append(StringBuilder text, FramePerformanceMetric metric, string label)
    {
        var statistics = GetStatistics(metric);
        text.Append(label).Append(": ");
        if (statistics.AverageMilliseconds is not double average) {
            text.AppendLine("unavailable");
            return;
        }
        text.Append(average.ToString("0.00"));
        text.Append(" / ").Append(statistics.P95Milliseconds?.ToString("0.00") ?? "collecting").AppendLine();
    }
}
