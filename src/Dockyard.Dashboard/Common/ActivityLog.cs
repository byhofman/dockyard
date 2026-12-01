using System.Collections.ObjectModel;
using Avalonia.Threading;

namespace Dockyard.Dashboard.Common;

enum ActivityKind { Step, Detail, Command, Info, Error }

sealed record ActivityEntry(DateTime Time, string Text, ActivityKind Kind)
{
    public string TimeText => Time.ToString("HH:mm:ss");
    public bool IsStep => Kind == ActivityKind.Step;
    public bool IsDetail => Kind == ActivityKind.Detail;
    public bool IsCommand => Kind == ActivityKind.Command;
    public bool IsInfo => Kind == ActivityKind.Info;
    public bool IsError => Kind == ActivityKind.Error;
    public override string ToString() => $"{TimeText}  {(Kind == ActivityKind.Detail ? "  " : "")}{Text}";
}

// What the dashboard does, out of the way: the footer shows the step at hand, and a click on it shows the rest.
sealed class ActivityLog : Observable
{
    const int Kept = 500;
    const string Ready = "Ready";
    readonly List<ActivityEntry> running = [];
    string current = Ready;
    bool currentIsError;
    bool isOpen;

    public ActivityLog()
    {
        ToggleCommand = new Command(() => { IsOpen = !IsOpen; return Task.CompletedTask; });
        ClearCommand = new Command(() => { Clear(); return Task.CompletedTask; });
    }

    public ObservableCollection<ActivityEntry> Lines { get; } = [];
    public bool HasLines => Lines.Count > 0;
    public Command ToggleCommand { get; }
    public Command ClearCommand { get; }
    public string Current { get => current; private set => Set(ref current, value); }
    public bool CurrentIsError { get => currentIsError; private set => Set(ref currentIsError, value); }
    public bool IsWorking => running.Count > 0;
    public bool IsOpen { get => isOpen; set => Set(ref isOpen, value); }
    public string Text => string.Join(Environment.NewLine, Lines);

    public void Note(string line, ActivityKind kind = ActivityKind.Detail)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Note(line, kind));
            return;
        }
        line = line.Trim();
        if (line.Length == 0) return;
        Add(new ActivityEntry(DateTime.Now, line, kind));
    }

    // Until it is disposed, the footer shows that something runs, and clearing the log keeps its step.
    public IDisposable Working(string what)
    {
        var step = new ActivityEntry(DateTime.Now, what.Trim(), ActivityKind.Step);
        Add(step);
        running.Add(step);
        Raise(nameof(IsWorking));
        return new Done(() =>
        {
            running.Remove(step);
            Raise(nameof(IsWorking));
            if (running.Count == 0 && Lines.LastOrDefault()?.Kind is not (ActivityKind.Info or ActivityKind.Error)) Current = Ready;
        });
    }

    // Finished work and errors leave the log and the footer; what still runs stays in both.
    void Clear()
    {
        Lines.Clear();
        foreach (var step in running) Lines.Add(step);
        Raise(nameof(HasLines));
        Show(running.LastOrDefault());
    }

    void Add(ActivityEntry entry)
    {
        Lines.Add(entry);
        if (Lines.Count == 1) Raise(nameof(HasLines));
        while (Lines.Count > Kept) Lines.RemoveAt(0);
        if (entry.Kind != ActivityKind.Command) Show(entry);
    }

    void Show(ActivityEntry? entry)
    {
        // The footer is one line; the whole message stays in the log.
        Current = entry is null ? Ready : entry.Text.Split('\n', 2)[0].TrimEnd();
        CurrentIsError = entry?.Kind == ActivityKind.Error;
    }

    sealed class Done(Action done) : IDisposable
    {
        bool disposed;
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (Dispatcher.UIThread.CheckAccess()) done();
            else Dispatcher.UIThread.Post(done);
        }
    }
}
