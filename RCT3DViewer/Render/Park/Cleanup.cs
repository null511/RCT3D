namespace RCT3D.Render.Park;

/// <summary>
/// Provides helpers for running cleanup actions and reporting failures.
/// </summary>
/// <remarks>Cleanup failures are collected and reported together as an aggregate exception after all actions have
/// run.</remarks>
internal sealed class Cleanup
{
    public static void Aggregate(Action<CleanupBuilder> action)
    {
        var builder = new CleanupBuilder();

        action(builder);

        builder.ThrowIfFailed();
    }

    internal sealed class CleanupBuilder
    {
        private List<Exception>? failures;


        public CleanupBuilder Run(Action action)
        {
            try {
                action();
            }
            catch (Exception exception) {
                (failures ??= []).Add(exception);
            }

            return this;
        }

        public void ThrowIfFailed()
        {
            if (failures is not null)
                throw new AggregateException("Resource cleanup failed.", failures);
        }
    }
}
