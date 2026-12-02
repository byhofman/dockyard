using System.Diagnostics;
using Dockyard.Core;
using Dockyard.Engine;
using Dockyard.Engine.Transport;
using Dockyard.Setup;
using Dockyard.Shared;

namespace Dockyard.Tray;

// The tray's state and what its menu does, through the facade. The dashboard's window is not here: the tray only asks for it.
sealed class TrayController : ITrayActions
{
    readonly DockyardSetup setup;
    readonly Action quit;
    string? busy;
    string? problem;
    // A background duty's failure while the engine was down, such as it not starting at logon: the engine running again makes it past.
    bool problemFromDuty;
    bool activeRunning;
    bool updateAvailable;
    string? updateVersion;
    (string What, Func<Task> Action)? failed;
    IReadOnlyList<TrayContainer> containers = [];
    KubeContexts kube = new([], null);
    bool refreshingContainers;

    readonly Func<DashboardCommand, bool> sendToDashboard;
    readonly Action<ShellTerminal.Command> openTerminal;
    readonly Func<string, bool> onPath;
    readonly ErrorLog errors;
    readonly FailureStretch refreshing;
    readonly FailureStretch listing;

    public TrayController(DockyardSetup setup, Action quit, Func<DashboardCommand, bool>? sendToDashboard = null, Action<ShellTerminal.Command>? openTerminal = null, Func<string, bool>? onPath = null, ErrorLog? errors = null)
    {
        this.setup = setup;
        this.quit = quit;
        this.sendToDashboard = sendToDashboard ?? DashboardPipe.TrySend;
        this.openTerminal = openTerminal ?? (command => Start(new ProcessStartInfo(command.File, command.Args)));
        this.onPath = onPath ?? ShellTerminal.OnPath;
        this.errors = errors ?? ErrorLog.For("tray");
        refreshing = new FailureStretch(this.errors.Write, "Refreshing the menu");
        listing = new FailureStretch(this.errors.Write, "Listing containers");
        Menu = new TrayMenu(this);
    }

    public TrayMenu Menu { get; }

    // After every change of what the menu shows.
    public event Action? Changed;

    readonly List<Task> background = [];

    void Background(Task task)
    {
        lock (background)
        {
            background.RemoveAll(t => t.IsCompleted);
            background.Add(task);
        }
    }

    // Done when everything the controller started on its own has finished, including what that started in turn; until then
    // it can still write to its log.
    public async Task Settled()
    {
        while (true)
        {
            Task[] running;
            lock (background) running = [.. background.Where(t => !t.IsCompleted)];
            if (running.Length == 0) return;
            await Task.WhenAll(running);
        }
    }

    public void UpdatesFound(IReadOnlyList<ComponentRow> rows)
    {
        updateAvailable = rows.Count > 0;
        updateVersion = rows.FirstOrDefault(r => r.Flag == "cli")?.Newest?.TrimStart('v');
        Background(Refresh());
    }

    public void Report(SetupProgress progress)
    {
        if (progress.Kind is SetupProgressKind.Warning or SetupProgressKind.Error) errors.Write(progress.Line);
        if (progress.Kind != SetupProgressKind.Error) return;
        problem = progress.Line;
        problemFromDuty = !activeRunning;
        failed = null;
        Background(Refresh());
    }

    // Never throws: a tick that fails keeps what was shown, writes why to the tray's log, and the next tick tries again.
    public async Task Refresh()
    {
        try
        {
            await RefreshCore();
            refreshing.Recovered();
        }
        catch (Exception e) { refreshing.Failed(e); }
    }

    async Task RefreshCore()
    {
        List<TrayEngine> engines = [];
        var active = setup.ActiveEngine();
        var installed = setup.InstalledEngines();
        foreach (var e in setup.Engines)
            engines.Add(new TrayEngine(e.Id, e.Name, await IsRunning(e.Id), e.Id == active, installed.Contains(e)));
        activeRunning = engines.Any(e => e.Active && e.Running);
        var lost = activeRunning ? null : await Lost(active);
        if (problemFromDuty && activeRunning)
        {
            problem = null;
            problemFromDuty = false;
        }
        if (setup.KnownUpdates() is { } updates) updateAvailable = updates.Count > 0;
        if (!updateAvailable) updateVersion = null;
        kube = ReadKubeContexts();
        Menu.Update(new TrayState(engines, setup.HasDashboard, containers, busy, updateAvailable, problem ?? lost, kube.Names, kube.Current, updateVersion, failed is not null));
        Changed?.Invoke();
        Background(RefreshContainers(engines.FirstOrDefault(e => e.Active && e.Running)));
    }

    // A kubeconfig that cannot be read leaves the submenu out until it can.
    KubeContexts ReadKubeContexts()
    {
        try { return setup.KubeContexts(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new KubeContexts([], null); }
    }

    // What dockyard-host says about a stopped engine it is starting again, or gave up on.
    async Task<string?> Lost(string engine)
    {
        try { return await setup.Recovery(engine) is { State: not RecoveryState.Restarted } recovery ? recovery.Text : null; }
        catch (Exception e) when (e is IOException or InvalidOperationException) { return null; }
    }

    async Task<bool> IsRunning(string engine)
    {
        try { return await setup.IsRunning(engine); }
        catch (Exception e) when (e is IOException or InvalidOperationException) { return false; }
    }

    async Task RefreshContainers(TrayEngine? running)
    {
        if (refreshingContainers) return;
        refreshingContainers = true;
        try
        {
            // A list that cannot be read is emptied rather than kept: its Start and Stop would act on states that are gone.
            List<TrayContainer> found = [];
            if (running is not null)
            {
                try
                {
                    using var docker = Docker(running.Id);
                    found = TrayContainers.From(await docker.ListContainersAsync(all: true));
                    listing.Recovered();
                }
                catch (Exception e) { listing.Failed(e); }
            }
            if (found.SequenceEqual(containers)) return;
            containers = found;
            await Refresh();
        }
        finally { refreshingContainers = false; }
    }

    DockerClient Docker(string engine) => new(DockerEndpoint.Parse(setup.Engines.First(e => e.Id == engine).Endpoint));

    string Name(string engine) => setup.Engines.FirstOrDefault(e => e.Id == engine)?.Name ?? engine;

    // One thing at a time: while it runs the menu says so, and a failure stays in the menu, with Try again, until the next thing runs.
    async Task Run(string what, Func<Task> action)
    {
        if (busy is not null) return;
        busy = what;
        problem = null;
        problemFromDuty = false;
        failed = null;
        await Refresh();
        try { await action(); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            problem = $"{what} failed: {errors.Explain(e, what)}";
            failed = (what, action);
        }
        finally
        {
            busy = null;
            await Refresh();
        }
    }

    public void StartEngine(string id) => Background(Run($"Starting {Name(id)} engine", () => setup.StartEngine(id)));
    public void StopEngine(string id) => Background(Run($"Stopping {Name(id)} engine", () => setup.StopEngine(id)));
    public void UseEngine(string id) => Background(Run($"Switching to {Name(id)} containers", () => setup.UseEngine(id)));

    public void Container(TrayContainer container, ContainerCommand command) => Background(Run($"{command} {container.Name}", async () =>
    {
        using var docker = Docker(setup.ActiveEngine());
        switch (command)
        {
            case ContainerCommand.Start: await docker.StartContainerAsync(container.Id); break;
            case ContainerCommand.Stop: await docker.StopContainerAsync(container.Id); break;
            case ContainerCommand.Restart: await docker.RestartContainerAsync(container.Id); break;
        }
    }));

    public void TryAgain()
    {
        if (failed is { } last) Background(Run(last.What, last.Action));
    }

    // The dashboard's Updates & components, which names each update; without the dashboard, dockyard update in a terminal.
    public void Update()
    {
        if (setup.DashboardExe is { } exe && File.Exists(exe)) OpenDashboard(SectionId.Tools);
        else OpenTerminal(() => ShellTerminal.Running(["update"], ShellTerminal.ThisSystem, onPath));
    }

    public void UseKubeContext(string name) => Background(Run($"Switching to {name}", () => Task.Run(() => setup.UseKubeContext(name))));

    // A terminal running dockyard ctx, so the shell is pinned to the context the same way as from a command line.
    public void OpenShell(string context) => OpenTerminal(() => ShellTerminal.For(context, ShellTerminal.ThisSystem, onPath));

    // Opened by someone rather than by the login item: the dashboard where there is one, otherwise a terminal with what the
    // dockyard command does, so that it is clear Dockyard is there.
    public void Opened()
    {
        if (setup.DashboardExe is { } exe && File.Exists(exe)) OpenDashboard(null);
        else OpenTerminal(() => ShellTerminal.Running(["--help"], ShellTerminal.ThisSystem, onPath));
    }

    void OpenTerminal(Func<ShellTerminal.Command> command)
    {
        try { openTerminal(command()); }
        catch (InvalidOperationException e)
        {
            problem = errors.Explain(e, "terminal");
            failed = null;
            Background(Refresh());
        }
    }

    public void OpenWeb(int port) => Start(new ProcessStartInfo($"http://127.0.0.1:{port}") { UseShellExecute = true });

    // The dashboard is started first when it is not running, and then asked to show the section.
    public void OpenDashboard(SectionId? section)
    {
        if (sendToDashboard(new DashboardCommand.Show(section))) return;
        if (setup.DashboardExe is { } exe && File.Exists(exe)) Start(new ProcessStartInfo(exe, DashboardPipe.Arguments(section)) { UseShellExecute = false });
    }

    void Start(ProcessStartInfo start)
    {
        try { Process.Start(ForChild(start))?.Dispose(); }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            problem = errors.Explain(e, "start a process");
            failed = null;
            Background(Refresh());
        }
    }

    // launchd's name for the tray's job, inherited, makes macOS end the dashboard as it starts (SIGTRAP, exit 133): the
    // name is the tray's, not the dashboard's.
    internal static ProcessStartInfo ForChild(ProcessStartInfo start)
    {
        if (!start.UseShellExecute) start.Environment.Remove("XPC_SERVICE_NAME");
        return start;
    }

    // The dashboard goes with the tray: with no tray its window would have no way to be shown or ended.
    public void Quit()
    {
        sendToDashboard(new DashboardCommand.Quit());
        quit();
    }
}
