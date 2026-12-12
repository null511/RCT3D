using RCT3D.Render;
using System.Diagnostics;

namespace RCT3D.Audio;

internal sealed class AudioWorkerProfile
{
    private const int Capacity = 240;
    private readonly double[] samples = new double[Capacity];
    private readonly double[] scratch = new double[Capacity];
    private Configuration configuration = new(false, 0, 0);
    private Configuration? activeConfiguration;
    private Result? result;
    private int count;
    private int next;
    private long lastPublished;

    public void Configure(bool enabled, int generation, long epoch)
    {
        var current = Volatile.Read(ref configuration);
        if (current.Enabled != enabled || current.Generation != generation || current.Epoch != epoch)
            Volatile.Write(ref configuration, new Configuration(enabled, generation, epoch));
    }

    public TimingStatistics GetStatistics(int generation)
    {
        var current = Volatile.Read(ref configuration);
        var published = Volatile.Read(ref result);
        return current.Enabled && current.Generation == generation && published?.Configuration == current
            ? published.Statistics : new TimingStatistics(0, null, null);
    }

    public long BeginCycle()
    {
        var current = Volatile.Read(ref configuration);
        if (activeConfiguration != current) {
            activeConfiguration = current;
            Reset();
        }
        return current.Enabled ? Stopwatch.GetTimestamp() : 0;
    }

    public void EndCycle(long start)
    {
        if (start == 0 || activeConfiguration != Volatile.Read(ref configuration)) return;

        samples[next] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        next = (next + 1) % Capacity;
        count = Math.Min(count + 1, Capacity);
        var now = Stopwatch.GetTimestamp();
        if (lastPublished != 0 && Stopwatch.GetElapsedTime(lastPublished, now).TotalSeconds < 0.5) return;
        lastPublished = now;

        Array.Copy(samples, scratch, count);
        var sum = 0.0;
        for (var i = 0; i < count; i++) sum += scratch[i];
        double? p95 = null;
        if (count >= 20) {
            Array.Sort(scratch, 0, count);
            p95 = scratch[(int)Math.Ceiling(count * 0.95) - 1];
        }
        Volatile.Write(ref result, new Result(activeConfiguration!, new TimingStatistics(count, sum / count, p95)));
    }

    public void Reset()
    {
        count = 0;
        next = 0;
        lastPublished = 0;
        Volatile.Write(ref result, null);
    }

    private sealed record Configuration(bool Enabled, int Generation, long Epoch);
    private sealed record Result(Configuration Configuration, TimingStatistics Statistics);
}
