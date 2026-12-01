namespace Dockyard.Dashboard.Common;

// What went wrong: written in full to the dashboard's log, so it leaves a trace to report, and shown in plain words (see
// ErrorLog.Explain).
static class Failures
{
    public static string LogFile { get; set; } = ErrorLog.For("dashboard").File;

    public static Action<string>? Show { get; set; }

    public static void Report(Exception ex, string where, bool show = true)
    {
        var text = Explain(ex, where);
        if (show) Show?.Invoke(text);
    }

    public static string Explain(Exception ex, string where) => new ErrorLog(LogFile).Explain(ex, where);

    // What to show for a failure that is written down elsewhere, such as one a loop retries.
    public static string Text(Exception ex) => new ErrorLog(LogFile).Text(ex);

    public static void Write(Exception ex, string where) => new ErrorLog(LogFile).Write(ex, where);

    public static void Write(string line) => new ErrorLog(LogFile).Write(line);
}
