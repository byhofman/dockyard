namespace Dockyard.Dashboard.Shell;

// What went wrong where nothing caught it: written to a log of its own, so a crash leaves a trace to report, and shown
// when the window is up.
static class Failures
{
    public static string LogFile { get; set; } = ErrorLog.For("dashboard").File;

    public static Action<string>? Show { get; set; }

    public static void Report(Exception ex, string where, bool show = true)
    {
        Write(ex, where);
        if (show) Show?.Invoke($"Something went wrong: {ex.Message}. The details are in {LogFile}.");
    }

    public static void Write(Exception ex, string where) => new ErrorLog(LogFile).Write(ex, where);

    public static void Write(string line) => new ErrorLog(LogFile).Write(line);
}
