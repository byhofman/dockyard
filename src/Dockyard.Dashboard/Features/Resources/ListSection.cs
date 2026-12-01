using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Features.Resources;

// What every list screen shares, Containers included: its engine and the work it runs, one piece at a time, with the
// busy bar saying what runs and a toast saying what failed.
abstract class ListSection : Observable
{
    string? busy;

    protected ListSection(ShellViewModel shell, EngineSession session)
    {
        Shell = shell;
        Session = session;
    }

    protected ShellViewModel Shell { get; }
    public EngineSession Session { get; }

    public string? Busy { get => busy; protected set { if (Set(ref busy, value)) Raise(nameof(IsBusy)); } }
    public bool IsBusy => Busy is not null;

    protected Task Run(string what, Func<DockerClient, Task> action) =>
        Session.Client is { } client ? Run(what, () => action(client)) : Task.CompletedTask;

    protected async Task Run(string what, Func<Task> action)
    {
        Busy = what;
        using var working = Shell.Activity.Working(what);
        try { await action(); }
        catch (Exception ex) { Shell.ShowError(Failures.Explain(ex, what)); }
        finally { Busy = null; }
    }

    // One action on each of several rows without a question: the bar says how far it is, it goes on past a failure, and
    // the failures come together in one toast.
    protected async Task Each<T>(string verb, IReadOnlyList<T> items, Func<T, string> name, Func<DockerClient, T, Task> action)
    {
        if (Session.Client is not { } client || items.Count == 0 || IsBusy) return;
        var failed = new List<string>();
        using var working = Shell.Activity.Working($"{verb} {SectionViewModel.Names(items.Select(name).ToList())}");
        try
        {
            for (var i = 0; i < items.Count; i++)
            {
                Busy = items.Count == 1 ? $"{verb} {name(items[i])}…" : $"{verb} {i + 1} of {items.Count}: {name(items[i])}…";
                try { await action(client, items[i]); }
                catch (Exception ex) { failed.Add($"{name(items[i])}: {Failures.Explain(ex, verb)}"); }
            }
        }
        finally { Busy = null; }
        if (failed.Count > 0) Shell.ShowError(string.Join("\n", failed));
    }
}
