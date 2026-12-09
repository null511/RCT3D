namespace RCT3D.Loading;

internal enum ParkLoadPhase
{
    Startup,
    Renderer,
    Native,
    Scene,
    Upload,
    Activation
}

internal sealed record ParkLoadSnapshot(string TaskName, float OverallFraction, float? TaskFraction);

internal sealed class ParkLoadProgress
{
    private static readonly float[] boundaries = [0f, 0.10f, 0.25f, 0.45f, 0.80f, 0.98f, 1f];
    private ParkLoadSnapshot snapshot = new("Preparing park loading...", 0f, null);

    public ParkLoadSnapshot Snapshot => Volatile.Read(ref snapshot);

    public ParkLoadTaskProgress BeginTask(ParkLoadPhase phase, int index, int count, string name)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, index + 1);
        var start = boundaries[(int)phase];
        var length = boundaries[(int)phase + 1] - start;
        var task = new ParkLoadTaskProgress(this, name, start + length * index / count, length / count);
        task.ReportIndeterminate();
        return task;
    }

    internal void Publish(string name, float overall, float? fraction)
    {
        var previous = Snapshot;
        Volatile.Write(ref snapshot, new(name, Math.Max(previous.OverallFraction, Math.Clamp(overall, 0f, 0.999f)), fraction));
    }

    public void Complete() => Volatile.Write(ref snapshot, new("Park ready", 1f, 1f));
}

internal sealed class ParkLoadTaskProgress(ParkLoadProgress progress, string name, float start, float length)
{
    public void ReportIndeterminate() => progress.Publish(name, start, null);

    public void Report(int completed, int total)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        ArgumentOutOfRangeException.ThrowIfNegative(completed);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(completed, total);
        var fraction = total == 0 ? 1f : (float)completed / total;
        progress.Publish(name, start + length * fraction, fraction);
    }

    public void Complete() => progress.Publish(name, start + length, 1f);
}

internal sealed record ParkLoadStep(string Name, Action Execute);

internal sealed class ParkLoadWork
{
    private readonly ParkLoadProgress progress;
    private readonly ParkLoadPhase phase;
    private readonly IReadOnlyList<ParkLoadStep> steps;
    private readonly int taskCount;
    private int index;
    private int taskIndex;
    private int taskStart;
    private int taskEnd;
    private ParkLoadTaskProgress? task;

    public ParkLoadWork(ParkLoadProgress progress, ParkLoadPhase phase, IReadOnlyList<ParkLoadStep> steps)
    {
        this.progress = progress;
        this.phase = phase;
        this.steps = steps;
        for (var i = 0; i < steps.Count; i++)
            if (i == 0 || steps[i].Name != steps[i - 1].Name)
                taskCount++;
    }

    public bool Advance()
    {
        if (index == steps.Count) return true;
        if (task is not null) {
            steps[index].Execute();
            index++;
            task.Report(index - taskStart, taskEnd - taskStart);
            if (index == taskEnd) {
                task = null;
                taskIndex++;
            }
        }
        if (index == steps.Count) return true;
        if (task is null) {
            taskStart = index;
            taskEnd = index + 1;
            while (taskEnd < steps.Count && steps[taskEnd].Name == steps[index].Name)
                taskEnd++;
            task = progress.BeginTask(phase, taskIndex, taskCount, steps[index].Name);
            if (taskEnd - taskStart > 1)
                task.Report(0, taskEnd - taskStart);
        }
        return false;
    }
}
