using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Parts.Logs;

namespace Dockyard.Dashboard.Shell;

// One tab of the log panel: the dashboard's own activity, or the logs of a container or a compose project.
sealed class LogTab : Observable, IDisposable
{
    public LogTab(string key, string title, LogsViewModel? logs, ActivityLog? activity)
    {
        Key = key;
        Title = title;
        Logs = logs;
        Activity = activity;
    }

    bool isSelected;
    bool isShown = true;

    public string Key { get; }
    public string Title { get; }
    public bool IsSelected { get => isSelected; set => Set(ref isSelected, value); }

    // Whether it is one of the logs shown side by side.
    public bool IsShown
    {
        get => isShown;
        set { if (Set(ref isShown, value)) ShownChanged?.Invoke(); }
    }

    public event Action? ShownChanged;
    public LogsViewModel? Logs { get; }
    public ActivityLog? Activity { get; }
    public bool IsActivity => Activity is not null;
    public bool IsLogs => Logs is not null;
    public bool CanClose => !IsActivity;
    public string Text => Activity?.Text ?? string.Join(Environment.NewLine, Logs?.Rows.Select(r => r.Line.Text) ?? []);
    public override string ToString() => Title;

    public void Dispose() => Logs?.Dispose();
}
