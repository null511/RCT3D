using Serilog;

namespace RCT3D.Workshop;

internal static class Program
{
    public static int Main()
    {
        Log.Logger = new LoggerConfiguration()
            .WriteTo.Console()
            .WriteTo.File("logs/workshop.txt", rollingInterval: RollingInterval.Day)
            .CreateLogger();
        try {
            using var application = new WorkshopApplication();
            application.Run();
            return 0;
        }
        catch (Exception ex) {
            Log.Fatal(ex, "Workshop terminated unexpectedly");
            return 1;
        }
        finally {
            Log.CloseAndFlush();
        }
    }
}
