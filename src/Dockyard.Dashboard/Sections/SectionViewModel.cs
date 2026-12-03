using System.Collections.ObjectModel;
using Avalonia.Threading;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Sections;

abstract class SectionViewModel : ListSection, ISearchable
{
    string? loadError;
    bool loaded;
    bool reloadQueued;

    protected SectionViewModel(INotifier notices, EngineSession session) : base(notices, session)
    {
        RetryCommand = new Command(Reload);
        // What another engine, or one that is gone, had must not stay on screen with buttons that act on it.
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EngineSession.ContextName) || e.PropertyName == nameof(EngineSession.State) && session.State == SessionState.Unavailable)
            {
                LoadError = null;
                Loaded = false;
                EngineGone();
            }
        };
    }

    protected virtual void EngineGone() { }

    // Why the last reload failed: what is on screen is then what an earlier one read.
    public string? LoadError { get => loadError; private set { if (Set(ref loadError, value)) Raise(nameof(HasLoadError)); } }
    public bool HasLoadError => loadError is not null;
    public Command RetryCommand { get; }

    // Whether the list has been read from this engine, so an empty one is empty and not still on its way.
    protected bool Loaded { get => loaded; set { if (Set(ref loaded, value)) Raise(nameof(IsEmpty)); } }

    // Nothing there at all, not only nothing the search or filter lets through.
    public virtual bool IsEmpty => false;

    protected string Filter { get; private set; } = "";
    protected bool Rebuilding { get; private set; }

    protected void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        Rebuilding = true;
        try
        {
            target.Clear();
            foreach (var item in items) target.Add(item);
        }
        finally { Rebuilding = false; }
        Raise("Summary", nameof(IsEmpty));
    }

    public void ApplySearch(string text)
    {
        Filter = text;
        ApplyFilter();
    }

    public virtual void OnShown() { }

    protected abstract void ApplyFilter();

    public abstract Task Reload();

    protected static bool Matches(string filter, params string?[] values) =>
        filter.Length == 0 || values.Any(v => v?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true);

    protected void Ask(string title, string message, string confirmText, Func<Dialog, Task> action, string? option = null) =>
        Notices.Open(new Dialog(title, message, confirmText, action, danger: true, optionText: option));

    protected static string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";

    // The first few names of what an action takes, so a confirm says what goes and not only how many.
    internal static string Names(IReadOnlyCollection<string> names, int shown = 5) =>
        names.Count <= shown ? string.Join(", ", names) : $"{string.Join(", ", names.Take(shown))} and {names.Count - shown} more";

    protected DockerClient Client => Session.Client ?? throw new InvalidOperationException("The engine is not connected.");

    protected void ScheduleReload()
    {
        if (reloadQueued) return;
        reloadQueued = true;
        DispatcherTimer.RunOnce(async () =>
        {
            reloadQueued = false;
            await Reload();
        }, TimeSpan.FromMilliseconds(300));
    }

    protected async Task SafeReload(Func<DockerClient, Task> load)
    {
        if (Session.Client is not { } client || !Session.IsConnected) return;
        try
        {
            await load(client);
            LoadError = null;
            Loaded = true;
        }
        catch (Exception ex) when (ex is DockerException or EngineUnavailableException or HttpRequestException or IOException)
        {
            LoadError = $"This could not be read again, so it may be out of date. {Failures.Explain(ex, "reload")}";
        }
    }
}
