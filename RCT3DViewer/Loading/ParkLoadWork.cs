namespace RCT3D.Loading;

internal sealed class ParkLoadWork
{
    private readonly ParkLoadProgress progress;
    private readonly ParkLoadPhase phase;
    private readonly IReadOnlyList<ParkLoadStep> steps;
    private readonly int taskCount;

    private ParkLoadTaskProgress? task;
    private int index;
    private int taskIndex;
    private int taskStart;
    private int taskEnd;


    public ParkLoadWork(ParkLoadProgress progress, ParkLoadPhase phase, IReadOnlyList<ParkLoadStep> steps)
    {
        this.progress = progress;
        this.phase = phase;
        this.steps = steps;

        for (var i = 0; i < steps.Count; i++) {
            if (i == 0 || steps[i].Name != steps[i - 1].Name)
                taskCount++;
        }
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

internal sealed record ParkLoadStep(string Name, Action Execute);
