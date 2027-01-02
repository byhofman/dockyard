using Avalonia.Threading;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Store;

namespace Dockyard.Dashboard.Features.Containers;

// Every docker compose action on a project, from its row in the list or from its detail, and the compose files the list
// remembers. Compose runs one way: on the session's context, its command and output in Activity, and a failure thrown
// with compose's last line.
sealed class ComposeProjects(EngineSession session, ActivityLog activity, DashboardSettings settings, Action<Dialog> open, ComposeProjects.Runner? runner = null)
{
    public delegate Task<int> Runner(IReadOnlyList<string> args, Action<string> onLine, bool windowsEngine);

    readonly Runner run = runner ?? ((args, onLine, windows) => CliRunner.Run(args, onLine, windows));

    ContainerStore Store => session.Containers;

    public bool IsRecent(string project) => settings.RecentCompose.Any(r => r.Project == project);

    public void Forget(string project)
    {
        settings.RecentCompose.RemoveAll(r => r.Project == project);
        settings.Save();
        Store.SetRecents(settings.RecentCompose);
    }

    // A compose file opened here, or the one a running project was started from when docker did not record it.
    public void Remember(string path, string project)
    {
        settings.AddRecent(path, project);
        settings.Save();
        Store.SetRecents(settings.RecentCompose);
    }

    // From a dialog, its progress shows each line, and the shell already logs the dialog's step and progress in Activity.
    public async Task Run(ComposeProject project, string what, IReadOnlyList<string> verb, Dialog? dialog = null)
    {
        var args = ComposeCli.Args(session.CliContext, project, [.. verb]);
        var byName = ComposeCli.ArgsByName(session.CliContext, project, [.. verb]);
        using var working = dialog is null ? activity.Working($"{what} {project.Name}…") : null;
        dialog?.Report($"docker compose {string.Join(' ', verb)} {project.Name}…");
        var (exit, last) = await RunOnce(args, dialog);
        // A file can need variables only the shell that ran Up had. The containers it made are still found by their labels.
        if (exit != 0 && ComposeCli.WorksByName(verb[0]) && !args.SequenceEqual(byName) && !await FileLoads(project))
        {
            var note = $"The compose file of {project.Name} does not load here ({last}), so its containers are found by the project's name instead";
            if (dialog is null) activity.Note(note);
            else dialog.Report(note);
            (exit, last) = await RunOnce(byName, dialog);
        }
        if (exit != 0) throw new ComposeFailedException($"docker compose {verb[0]} failed for {project.Name}: {(last.Length > 0 ? last : $"exit code {exit}")}");
    }

    async Task<(int Exit, string Last)> RunOnce(IReadOnlyList<string> args, Dialog? dialog)
    {
        activity.Note($"docker {string.Join(' ', args)}", ActivityKind.Command);
        var last = "";
        var exit = await Docker(args, line =>
        {
            if (line.Trim() is not { Length: > 0 } text) return;
            last = text;
            if (dialog is null) activity.Note(text);
            else dialog.Report(text);
        });
        return (exit, last);
    }

    async Task<bool> FileLoads(ComposeProject project) =>
        await Docker(ComposeCli.Args(session.CliContext, project, "config", "--quiet"), _ => { }) == 0;

    async Task<int> Docker(IReadOnlyList<string> args, Action<string> onLine)
    {
        try { return await run(args, onLine, session.IsWindowsEngine); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            throw new ComposeFailedException($"Could not run docker compose: {Failures.Explain(ex, "compose")}");
        }
    }

    public void AskDown(ComposeProject project)
    {
        var volumes = DialogField.Check("Also remove its volumes, with the data in them", isChecked: false);
        var images = DialogField.Check("Also remove the images it built or pulled", isChecked: false);
        // Off by default: a project downed now is often upped again later from the same file.
        var forget = DialogField.Check("Also take it off the list here", isChecked: false);
        List<DialogField> fields = [volumes, images, .. IsRecent(project.Name) ? [forget] : Array.Empty<DialogField>()];
        open(new Dialog($"Remove the containers of {project.Name}?",
            "Stops and removes the project's containers and networks (docker compose down). Its volumes and images stay unless you tick them here, and Up makes the containers again from the compose file.",
            "Remove containers",
            d => Down(project, d, volumes.IsChecked, images.IsChecked, forget.IsChecked), danger: true, fields: fields));
    }

    public async Task Down(ComposeProject project, Dialog dialog, bool volumes = false, bool images = false, bool forget = false)
    {
        string[] verb = ["down", .. volumes ? ["--volumes"] : Array.Empty<string>(), .. images ? ["--rmi", "all"] : Array.Empty<string>()];
        await Run(project, "Removing the containers of", verb, dialog);
        if (forget) await Dispatcher.UIThread.InvokeAsync(() => Forget(project.Name));
    }
}
