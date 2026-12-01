using System.Collections.ObjectModel;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Parts.Logs;
using Dockyard.Dashboard.Sections;
using Dockyard.Engine;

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

// The panel across the bottom of the window: the activity log, and logs opened from a container or compose project,
// as tabs, or side by side.
sealed class LogPanel : Observable, ILogPanel
{
    readonly ActivityLog activity;
    LogTab selected;
    bool sideBySide;
    bool timeLocked = true;
    bool showTimestamps = DashboardSettings.Current.ShowLogTimestamps;
    bool syncing;

    public LogPanel(ActivityLog activity)
    {
        this.activity = activity;
        selected = new LogTab("activity", "Activity", null, activity) { IsSelected = true };
        Tabs.Add(selected);
        SelectCommand = new Command<LogTab>(t => { Selected = t; return Task.CompletedTask; });
        CloseTabCommand = new Command<LogTab>(t => { Close(t); return Task.CompletedTask; });
        ToggleSideBySideCommand = new Command(() => { SideBySide = !SideBySide; return Task.CompletedTask; });
        ToggleTimeLockCommand = new Command(() => { TimeLocked = !TimeLocked; return Task.CompletedTask; });
        ToggleTimestampsCommand = new Command(() => { ShowTimestamps = !ShowTimestamps; return Task.CompletedTask; });
        Tabs.CollectionChanged += (_, _) => { Raise(nameof(HasLogTabs)); RefreshShown(); };
        selected.ShownChanged += RefreshShown;
        RefreshShown();
        height = DashboardSettings.Current.PanelSize(HeightKey, 300);
    }

    public ObservableCollection<LogTab> Tabs { get; } = [];
    public ObservableCollection<LogTab> ShownTabs { get; } = [];
    const string HeightKey = "logs.panel";
    double height;

    public const double MinHeight = 120;

    // The page above keeps its header and a few rows, however small the window.
    public static double MaxHeightFor(double room) => Math.Max(MinHeight, room - 240);

    public static double Fit(double height, double room) => Math.Clamp(height, MinHeight, MaxHeightFor(room));

    public const double KeyStep = 16;

    public double Height
    {
        get => height;
        set { if (Set(ref height, Math.Round(value))) DashboardSettings.Current.SetPanelSize(HeightKey, height); }
    }

    void RefreshShown()
    {
        ShownTabs.Clear();
        foreach (var tab in Tabs.Where(t => t.IsShown)) ShownTabs.Add(tab);
        Raise(nameof(ShowsTimeLock));
    }
    public Command<LogTab> SelectCommand { get; }
    public Command<LogTab> CloseTabCommand { get; }
    public Command ToggleSideBySideCommand { get; }
    public Command ToggleTimeLockCommand { get; }
    public Command ToggleTimestampsCommand { get; }
    public bool HasLogTabs => Tabs.Count > 1;

    public LogTab Selected
    {
        get => selected;
        set
        {
            if (value is null || !Set(ref selected, value)) return;
            foreach (var tab in Tabs) tab.IsSelected = tab == value;
            Raise(nameof(SelectedIsActivity));
        }
    }

    public bool SelectedIsActivity => Selected.IsActivity;

    public bool SideBySide
    {
        get => sideBySide;
        set
        {
            if (!Set(ref sideBySide, value)) return;
            Raise(nameof(ShowsOne));
            Raise(nameof(ShowsTimeLock));
        }
    }

    // Whether scrolling one of the logs side by side takes the others to the same moment.
    public bool TimeLocked { get => timeLocked; set => Set(ref timeLocked, value); }

    // The time each line was logged at, before it, in every log in the panel.
    public bool ShowTimestamps
    {
        get => showTimestamps;
        set
        {
            if (!Set(ref showTimestamps, value)) return;
            foreach (var logs in Tabs.Select(t => t.Logs).OfType<LogsViewModel>()) logs.ShowTimestamps = value;
        }
    }

    public bool ShowsTimeLock => SideBySide && ShownTabs.Count(t => t.IsLogs) > 1;

    public bool ShowsOne => !SideBySide;

    // The same container's tab again rather than a second one.
    public void Open(string key, string title, DockerClient client, IReadOnlyList<LogSource> sources)
    {
        if (Tabs.FirstOrDefault(t => t.Key == key) is not { } tab)
        {
            var logs = new LogsViewModel { ShowTimestamps = ShowTimestamps };
            logs.Start(client, sources);
            logs.Scrolled += Sync;
            tab = new LogTab(key, title, logs, null);
            tab.ShownChanged += RefreshShown;
            Tabs.Add(tab);
        }
        Selected = tab;
        activity.IsOpen = true;
    }

    // The activity by itself, also when logs were side by side, where selecting a tab changes nothing shown.
    public void ShowActivity()
    {
        SideBySide = false;
        Selected = Tabs[0];
        activity.IsOpen = true;
    }

    // A group's containers, a tab each, side by side and by themselves.
    public void OpenSideBySide(DockerClient client, IReadOnlyList<(string Title, LogSource Source)> containers)
    {
        if (containers.Count == 0) return;
        foreach (var (title, source) in containers) Open(source.Id, title, client, [source]);
        var keys = containers.Select(c => c.Source.Id).ToHashSet();
        foreach (var tab in Tabs) tab.IsShown = keys.Contains(tab.Key);
        SideBySide = containers.Count > 1;
    }

    public void Close(LogTab tab)
    {
        if (!tab.CanClose || !Tabs.Remove(tab)) return;
        if (tab.Logs is { } logs) logs.Scrolled -= Sync;
        tab.Dispose();
        if (Selected == tab) Selected = Tabs[^1];
        if (!HasLogTabs) SideBySide = false;
    }

    // A person scrolling one of the logs side by side takes the others to the moment its top row is at, by their own
    // rows' times; back at its newest row, they all follow again. A row without a time moves nothing.
    internal void Sync(LogsViewModel source, DateTimeOffset? moment, bool atEnd)
    {
        if (syncing || !TimeLocked || !ShowsTimeLock || ShownTabs.All(t => t.Logs != source)) return;
        syncing = true;
        try
        {
            source.Follow = atEnd;
            foreach (var other in ShownTabs.Select(t => t.Logs).OfType<LogsViewModel>().Where(l => l != source))
            {
                if (atEnd) other.Follow = true;
                else if (moment is { } at)
                {
                    other.Follow = false;
                    other.ScrollTo(at);
                }
            }
        }
        finally { syncing = false; }
    }
}
