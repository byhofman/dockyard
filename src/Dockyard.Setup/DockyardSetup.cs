using System.Diagnostics;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Dockyard.Core;
using Dockyard.Engine;
using Dockyard.Engine.Transport;
using Dockyard.Hosts;
using Dockyard.Kind;

namespace Dockyard.Setup;

// Dockyard's blocks in the shells' profiles: the shells there are, the blocks written into or taken out of some of them, by
// id, and which of their profiles did not get one.
internal sealed record ShellProfiles(Func<IReadOnlyList<ShellSetup.Target>> Available, Action<ShellSetup.Part, bool, IReadOnlyList<string>, Action<string>> Apply,
    Func<ShellSetup.Part, IReadOnlyList<string>, IReadOnlyList<string>> Missing)
{
    public static ShellProfiles User { get; } = new(() => ShellSetup.Available(ShellPlaces.User),
        (part, on, ids, log) => ShellSetup.Apply(part, on, ids, log, ShellPlaces.User), (part, ids) => ShellSetup.Missing(part, ids, ShellPlaces.User).ToList());
}

public sealed record UpdateStatus(ComponentRow Row, string? Error);

// Version, Platform and the counts are null when the engine does not run, or did not say.
public sealed record EngineStatus(bool Running, string? Version, string? Platform, int? Containers, int? RunningContainers);

// Everything a front end can do with Dockyard's install, its components, its settings and its engines. A front end parses its
// input, calls this and shows the progress; what to install, in which order and what a setting does is decided here.
// An argument that names nothing here throws ArgumentException; a request this machine refuses, InvalidOperationException.
public sealed partial class DockyardSetup : IDisposable
{
    public const int Ok = 0;
    public const int Failed = 1;
    public const int WrongArguments = 2;
    public const int RebootRequired = 3010;

    readonly IEngineHost host;
    readonly Settings settings;
    readonly ShellProfiles shell;
    // The releases the last check found, which an update installs.
    readonly ConcurrentDictionary<string, Release?> newest = new();

    internal DockyardSetup(IEngineHost host, Settings settings, ShellProfiles? shell = null)
    {
        this.host = host;
        this.settings = settings;
        this.shell = shell ?? ShellProfiles.User;
        Updates.InstalledComponent = InstalledComponent(host);
        Updates.IncludePrereleases = () => settings.OnDisk().IncludePrereleases;
        Duties = new BackgroundDuties(this, host, settings);
        ClusterAgent = () => AgentClient.For(DockerEndpoint.Parse(host.Engines[0].Endpoint));
    }

    // The engine's release version is not what its installed version is (Docker's), so it goes by its latest.
    internal static Func<string, Task<SemVer?>> InstalledComponent(IEngineHost host) => component => component switch
    {
        Updates.CliComponent => host.Installed(nameof(Component.DockyardCli)),
        Updates.DashboardComponent => host.Installed(ComponentRules.DashboardId),
        Updates.TrayComponent => host.Installed(ComponentRules.TrayId),
        _ => Task.FromResult<SemVer?>(null),
    };

    public static DockyardSetup ForThisMachine() => new(HostFactory.Create(), Settings.Load());

    // For an app's command-line run, which does every step itself: nothing of it stays running for a step to replace.
    public static DockyardSetup ForCommandLine() => new(HostFactory.Create(), Settings.Load()) { Caller = null };

    // Dockyard itself is being replaced, and the process that asked should exit.
    public event Action? ExitRequested;

    // The elevated half of an install, which Windows starts as this program with --machine-*.
    public static bool IsElevatedWorker(string[] args) => OperatingSystem.IsWindows() && Elevation.IsWorker(args);
    public static int RunElevatedWorker(string[] args) =>
        OperatingSystem.IsWindows() ? Elevation.Worker(args) : throw new PlatformNotSupportedException("The elevated step is for Windows");

    public const string DashboardFlag = "dashboard";
    public const string TrayFlag = "tray";

    // A person can be asked here: the input and the output are a terminal.
    public static bool HasTerminal => Terminal.IsAttached;
    // A desktop session, where the tray and the dashboard can show.
    public static bool HasDesktop => Session.HasDesktop();

    // A Windows app without a console of its own writes to the one it was started from, such as winget's.
    public static void AttachParentConsole() => Terminal.AttachParent();

    public bool IsInstalled => host.IsInstalled;
    public bool HasDashboard => host.HasDashboard;
    public string? DashboardExe => host.DashboardExe;
    public BackgroundDuties Duties { get; }

    // Releases what this process holds of an engine, such as the macOS VM it started.
    public void Dispose() => host.ReleaseResources();

    // Engines

    public IReadOnlyList<EngineInfo> Engines => host.Engines;
    public Task<bool> IsRunning(string id) => host.IsRunning(Engine(id).Id);

    // Outside the tray, which holds the Linux engine's relay on Windows, an engine runs when its endpoint answers.
    public async Task<bool> IsAnswering(string id)
    {
        var engine = Engine(id);
        if (await host.IsRunning(engine.Id)) return true;
        var endpoint = DockerEndpoint.Parse(engine.Endpoint);
        // A pipe nobody serves makes the connect wait out its whole timeout.
        if (endpoint.Kind == EndpointKind.NamedPipe && !Dockyard.Shared.LocalPipe.Exists(endpoint.Address)) return false;
        try
        {
            using var client = new Dockyard.Engine.DockerClient(endpoint);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await client.PingAsync(timeout.Token);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or TimeoutException or Dockyard.Engine.EngineUnavailableException) { return false; }
    }
    public string ActiveEngine() => host.ActiveEngine();

    // Its version and containers as the engine itself reports them, when it answers.
    public async Task<EngineStatus> Status(string id)
    {
        var engine = Engine(id);
        if (!await IsAnswering(engine.Id)) return new(false, null, null, null, null);
        try
        {
            using var client = new Dockyard.Engine.DockerClient(Dockyard.Engine.Transport.DockerEndpoint.Parse(engine.Endpoint));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var version = await client.VersionAsync(timeout.Token);
            var containers = await client.ListContainersAsync(all: true, timeout.Token);
            return new(true, version.Version, $"{version.Os}/{version.Arch}", containers.Count, containers.Count(c => c.State == "running"));
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or TimeoutException or Dockyard.Engine.EngineUnavailableException)
        {
            return new(true, null, null, null, null);
        }
    }

    // What the last check by any app found to have an update, less what was updated since; null before any check.
    public IReadOnlySet<string>? KnownUpdates() => UpdateState.Read(settings.Folder);

    // What a step this app handed over and closed for ended with, once.
    public HandedOverResult? TakeHandedOver() => HandedOver.Take(settings.Folder);
    public Task StartEngine(string id) => host.Start(Engine(id).Id);
    public Task StopEngine(string id) => host.Stop(Engine(id).Id);

    // Starts it and makes it docker's context, and stops the others when the setting says so.
    public async Task UseEngine(string id)
    {
        var engine = Engine(id);
        await host.Start(engine.Id);
        await host.UseContext(engine.Id);
        if (settings.StopOtherOnSwitch)
            foreach (var other in host.Engines.Where(e => e.Id != engine.Id)) await host.Stop(other.Id);
    }

    // The docker context kind and the clusters use.
    public string LinuxContext => Engine(EngineSettings.Linux).Context;

    EngineInfo Engine(string id) => host.Engines.FirstOrDefault(e => e.Id == id)
        ?? throw new ArgumentException($"No engine {id} here. Engines: {string.Join(", ", host.Engines.Select(e => e.Id))}");

    // Components

    IReadOnlyList<ComponentInfo> Catalog => host.Components;

    // From what is known without asking: no versions, and what is there as the settings and the files say.
    public IReadOnlyList<ComponentRow> Components() => Catalog.Select(c => Row(c, IsPresent(c.Id), null, null, null)).ToList();

    // With the installed versions and the newest releases from the index.
    public async Task<IReadOnlyList<ComponentRow>> ComponentsAsync(CancellationToken ct) =>
        (await Check(null, skipStoppedEngines: false, ct)).Select(c => c.Row).ToList();

    // Whether each component has an update, and why a check failed.
    public Task<IReadOnlyList<UpdateStatus>> CheckUpdates(CancellationToken ct) => CheckUpdates(null, ct);

    // names: components by id or flag, null for all of them.
    public async Task<IReadOnlyList<UpdateStatus>> CheckUpdates(IReadOnlyList<string>? names, CancellationToken ct) =>
        (await Check(names?.Select(n => Find(n).Id).ToHashSet(), skipStoppedEngines: false, ct)).Select(c => new UpdateStatus(c.Row, c.Error)).ToList();

    public Task UpdateAvailable(IReadOnlyList<UpdateStatus> checks, IProgress<SetupProgress> progress)
    {
        var ids = checks.Where(c => c.Row.CanUpdate).Select(c => c.Row.Id).ToList();
        return ids.Count == 0 ? Task.CompletedTask : Update(ids, progress);
    }

    internal sealed record ComponentCheck(ComponentRow Row, bool IsPresent, string? Error, bool CouldNotCheck, Release? Latest = null);

    // ids null checks everything, which the update checks count as a check. skipStoppedEngines: a component whose check
    // would start a stopped engine, such as the WSL distro, is left out.
    internal async Task<IReadOnlyList<ComponentCheck>> Check(IReadOnlyCollection<string>? ids, bool skipStoppedEngines, CancellationToken ct)
    {
        List<ComponentInfo> targets = [];
        foreach (var c in Catalog.Where(c => ids is null || ids.Contains(c.Id)))
            if (!skipStoppedEngines || c.CheckNeedsEngine is not { } needs || await host.IsRunning(needs)) targets.Add(c);
        var checks = await Task.WhenAll(targets.Select(c => Task.Run(() => CheckOne(c), ct)));
        foreach (var check in checks.Where(c => c.Error is null)) newest[check.Row.Id] = check.Latest;
        ct.ThrowIfCancellationRequested();
        if (ids is null) Duties.Checked(all: checks.All(c => c.Error is null));
        UpdateState.Checked(settings.Folder, checks.Where(c => c.Error is null).Select(c => (c.Row.Id, c.Row.CanUpdate)));
        return checks;
    }

    async Task<ComponentCheck> CheckOne(ComponentInfo c)
    {
        SemVer? installed = null;
        string? source = null;
        var present = false;
        try
        {
            installed = await host.Installed(c.Id);
            source = installed is null ? null : await host.Source(c.Id);
            present = c.Id == ComponentRules.DashboardId ? host.HasDashboard : installed is not null;
            var latest = await host.Latest(c.Id);
            return new ComponentCheck(Row(c, present, installed, latest, source), present, null, false, latest);
        }
        catch (Exception e)
        {
            return new ComponentCheck(Row(c, present, installed, null, source), present, e.Message, e is HttpRequestException http && Updates.IsRateLimited(http));
        }
    }

    // Without a check: what the settings say was removed on purpose, and the dashboard by its files.
    internal bool IsPresent(string id) => id == ComponentRules.DashboardId ? host.HasDashboard : !settings.RemovedComponents.Contains(id);

    internal string? Flag(string id) => Catalog.FirstOrDefault(c => c.Id == id)?.Flag;

    ComponentRow Row(ComponentInfo c, bool present, SemVer? installed, Release? latest, string? source) => new(
        c.Id,
        c.Title,
        c.Id is nameof(Component.DockyardCli) or ComponentRules.TrayId or ComponentRules.DashboardId ? "Dockyard" : Tools.Standalone.Any(t => t.Id == c.Id) ? "Kubernetes" : "Docker",
        installed?.ToString(),
        latest?.Version.ToString(),
        source ?? (Tools.Find(c.Id) is not null && settings.Source == ToolSource.PackageManager ? global::Dockyard.Setup.SettingDefinitions.PackageManager : global::Dockyard.Setup.SettingDefinitions.DockyardSource),
        c.RequiredBecause,
        c.Note,
        c.Flag,
        CanAdd: host.IsInstalled && c.IsOptional && !present,
        // Dockyard itself goes by Uninstall, which takes everything else along.
        CanRemove: host.IsInstalled && c.IsOptional && present && c.Id != SelfId && WhyNotRemovable(c.Id) is null,
        CanUpdate: installed is not null && latest is not null && latest.Version > installed)
    { HasData = c.IsEngine, Default = host.IsInstalled ? present : c.Default, Name = Name(c) };

    string? WhyNotRemovable(string id) =>
        ComponentRules.WhyNotRemovable(Catalog, id, Catalog.Where(c => IsPresent(c.Id)).Select(c => c.Id).ToHashSet());

    // A component by its id or its flag, as the command line names it.
    ComponentInfo Find(string name) =>
        Catalog.FirstOrDefault(c => string.Equals(c.Id, name, StringComparison.OrdinalIgnoreCase))
        ?? ComponentRules.ByFlag(Catalog, name)
        ?? Catalog.FirstOrDefault(c => string.Equals(c.RequiredFlag, name, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"There is no {name} here. Components: {string.Join(", ", Catalog.Select(Name))}");

    static string Name(ComponentInfo c) => c.Flag ?? c.RequiredFlag ?? c.Id;

    public Task Add(string id, IProgress<SetupProgress> progress)
    {
        var component = Find(id);
        if (!component.IsOptional) throw new InvalidOperationException($"{component.Title} is always installed: {component.RequiredBecause}");
        return Change(component, installed: true, removeData: false, progress);
    }

    // Removing an engine keeps its images unless removeData says otherwise.
    public Task Remove(string id, bool removeData, IProgress<SetupProgress> progress)
    {
        var component = Find(id);
        if (WhyNotRemovable(component.Id) is { } why) throw new InvalidOperationException(why);
        return Change(component, installed: false, removeData, progress);
    }

    async Task Change(ComponentInfo component, bool installed, bool removeData, IProgress<SetupProgress> progress)
    {
        var log = Log(progress);
        progress.Report(new SetupProgress($"{(installed ? "Adding" : "Removing")} {component.Title}", Step: 1, Steps: 1));
        if (HandsOver(component.Id))
        {
            HandOver(log, ["component", installed ? "add" : "remove", component.Flag ?? component.Id, .. removeData ? ["--remove-data"] : Array.Empty<string>()], [component.Id],
                $"{(installed ? "Added" : "Removed")} {component.Title}");
            return;
        }
        // Another front end may have changed them since this one started.
        settings.Reload();
        if (await host.SetComponent(log, component.Id, installed, removeData))
        {
            ExitRequested?.Invoke();
            return;
        }
        // The dashboard has its own way of staying gone: whether its files are there.
        if (component.Id == ComponentRules.DashboardId) return;
        if (installed) settings.RemovedComponents.Remove(component.Id);
        else if (!settings.RemovedComponents.Contains(component.Id)) settings.RemovedComponents.Add(component.Id);
        settings.Save();
        if (component.Id is nameof(Component.Kubectl) or nameof(Component.DockyardCli)) ApplyShell(log);
    }

    // ids null updates everything the index has a newer release of.
    public async Task Update(IReadOnlyList<string>? ids, IProgress<SetupProgress> progress)
    {
        var log = Log(progress);
        List<(string Component, Release? Release)> items = [];
        if (ids is null)
            items.AddRange((await Check(null, skipStoppedEngines: false, CancellationToken.None)).Where(c => c.Row.CanUpdate).Select(c => (c.Row.Id, c.Latest)));
        else
            foreach (var component in ids.Select(Find))
                items.Add((component.Id, newest.TryGetValue(component.Id, out var known) && known is not null ? known : await host.Latest(component.Id)));
        if (items.Count == 0)
        {
            log("Everything is up to date");
            return;
        }
        // Dockyard itself last: the command that does the rest is what it replaces.
        items = [.. items.OrderBy(i => i.Component == SelfId)];
        progress.Report(new SetupProgress($"Updating {string.Join(", ", items.Select(i => Find(i.Component).Title))}", Step: 1, Steps: 1));
        var mine = items.Where(i => HandsOver(i.Component, update: true)).ToList();
        var here = items.Except(mine).ToList();
        if (here.Count > 0)
        {
            var exits = await host.Update(log, here);
            UpdateState.Updated(settings.Folder, here.Select(i => i.Component));
            if (exits) ExitRequested?.Invoke();
        }
        if (mine.Count > 0) HandOver(log, ["update", .. mine.Select(i => i.Component)], mine.Select(i => i.Component).ToList(),
            $"Updated {string.Join(" and ", mine.Select(i => Find(i.Component).Title))}");
    }

    // Which of Dockyard's own apps this process is, null for a command-line run. An app does not change itself or replace
    // Dockyard: that step would stop or overwrite it halfway, so a command-line run of an installed app does it. Updating
    // the CLI goes there too, so that the CLI replaces itself.
    internal string? Caller { get; init; } = ThisApp.Caller(ThisApp.Current);
    internal Action<string, IReadOnlyList<string>, Reopen?> HandOff { get; init; } = StartCommand;
    internal Func<string, bool> AppExists { get; init; } = File.Exists;

    bool ReplacesDockyard(string id, bool update) => id == SelfId || update && id == nameof(Component.DockyardCli);
    bool HandsOver(string id, bool update = false) => Caller is not null && (id == Caller || ReplacesDockyard(id, update));

    // A dashboard that closes for the step is opened again when it is done, and shows the result; one the step removes is not.
    void HandOver(Action<string> log, IReadOnlyList<string> args, IReadOnlyList<string> ids, string done)
    {
        var running = Caller == ComponentRules.DashboardId ? RunningApp.Dashboard : RunningApp.Tray;
        var removesRunning = args is ["component", "remove", ..] && ids.Contains(Caller);
        var (app, exe) = ThisApp.HandOffTarget(running, removesRunning, AppExists, Paths.DockyardCliExe, host.DashboardExe);
        var command = SetupArguments.ForApp(app, args);
        var exits = ids.Any(id => id == Caller || ReplacesDockyard(id, update: true) && host.SelfUpdateStops(Caller!));
        var reopen = exits && running == RunningApp.Dashboard && !removesRunning && host.DashboardExe is { } dashboard ? new Reopen(dashboard, done) : null;
        HandOff(exe, command, reopen);
        var line = $"{(app == RunningApp.Cli ? "dockyard" : Paths.DashboardProcess)} {string.Join(' ', command)}";
        log(exits ? $"{line} finishes this, and this app closes so that it can" : $"{line} finishes this in the background");
        if (exits) ExitRequested?.Invoke();
    }

    // Detached, with its output in a log: the app that started it is gone before it is done.
    static void StartCommand(string exe, IReadOnlyList<string> args, Reopen? reopen)
    {
        Directory.CreateDirectory(Paths.SettingsDir);
        var log = Path.Combine(Paths.SettingsDir, "handed-over.log");
        var start = OperatingSystem.IsWindows()
            ? new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe")
            {
                Arguments = $"/d /s /c \"{string.Join(' ', new[] { exe }.Concat(args).Select(a => $"\"{a}\""))} <NUL >>\"{log}\" 2>&1\"",
            }
            : new ProcessStartInfo("/bin/sh", ["-c", $"exec \"$0\" \"$@\" </dev/null >>{Shell.ShQuote(log)} 2>&1", exe, .. args]);
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        if (reopen is not null) HandedOver.Pass(start, reopen);
        (Process.Start(start) ?? throw new InvalidOperationException($"Could not start {exe}")).Dispose();
    }

    // Clusters

    // The Linux engine's agent, which keeps kind's cloud provider, the forwarders and dockyard-nfs running; null for an engine
    // without one.
    internal Func<IClusterAgent?> ClusterAgent { get; init; }
    internal string ClusterFolder { get; init; } = ClusterDefinitions.Folder;

    // Read again for every call, so a changed $KUBECONFIG is followed.
    internal Func<HostKubeconfig> Kubeconfig { get; init; } = HostKubeconfig.FromEnvironment;

    // The contexts of the user's kubeconfig and the current one, which is null when none is set.
    public KubeContexts KubeContexts()
    {
        var (names, current) = Kubeconfig().Contexts();
        return new KubeContexts(names, current);
    }

    // Makes it the current context, as kubectl config use-context does.
    public void UseKubeContext(string name) => Kubeconfig().Use(name);

    // Writes a kubeconfig holding only this context, with its certificates inlined, for a shell of its own. The caller deletes the file.
    public string WriteContextKubeconfig(string context) => Kubeconfig().WriteContext(context);

    // Tells the engine's agent what every cluster's definition wants, after each change to one. With no Linux engine
    // running, as when only the Windows engine is, nothing is told: the agent keeps what it was told last. An agent that
    // answers with an error throws, since then nothing keeps the cloud provider, the forwarders or NFS running.
    public async Task PushClusterWants()
    {
        if (ClusterAgent() is not { } agent) return;
        try { await agent.SetClusterWantsAsync(ClusterDefinitions.Wants(ClusterFolder)); }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or TimeoutException) { }
        // An app update does not restart a running engine, so its agent can be older than the app until the engine's next start.
        catch (InvalidOperationException e) when (e.Message == "unknown request")
        {
            throw new InvalidOperationException("The Linux engine still runs the agent of an earlier Dockyard, which knows nothing of clusters. "
                + "Stop and start it (dockyard engine stop linux, then dockyard engine start linux) and try again.", e);
        }
        catch (InvalidOperationException e) { throw new InvalidOperationException($"The engine's agent refused the cluster settings: {e.Message}", e); }
    }

    // Setup

    // Installs, or brings an install up to date and in line with the request, keeping images and containers. Every outcome is
    // in the exit code and the progress; nothing throws.
    public async Task<int> Setup(SetupRequest request, IProgress<SetupProgress> progress, CancellationToken ct)
    {
        try
        {
            return await Apply(request, progress, ct);
        }
        catch (Exception ex)
        {
            progress.Report(new SetupProgress(ex.Message, SetupProgressKind.Error));
            return Failed;
        }
    }

    async Task<int> Apply(SetupRequest request, IProgress<SetupProgress> progress, CancellationToken ct)
    {
        var log = Log(progress);
        if (request.Resume)
        {
            progress.Report(new SetupProgress("Finishing the setup", Step: 1, Steps: 1));
            await host.Resume(log);
            if (request.Start) host.StartApp();
            log(host.DoneMessage(reboot: false));
            return Ok;
        }

        settings.Reload();
        var with = request.With.Select(FlagFor).ToList();
        var without = request.Without.Select(FlagFor).ToList();
        List<string> problems = [.. with.Intersect(without).Select(both => $"{both} is both wanted and not wanted")];
        bool? dashboardAsked = with.Contains(DashboardFlag) ? true : without.Contains(DashboardFlag) || request.Headless && !host.IsInstalled ? false : null;
        var dashboard = DashboardChoice.Resolve(dashboardAsked, host.IsInstalled, host.HasDashboard, Catalog.FirstOrDefault(c => c.Id == ComponentRules.DashboardId)?.Default ?? true);
        problems.AddRange(ComponentRules.Problems(Catalog, with, without, [.. settings.RemovedComponents, .. dashboard ? [] : new[] { ComponentRules.DashboardId }]));
        var shellDefinition = request.Shells is null ? null : Definition(global::Dockyard.Setup.SettingDefinitions.Shells);
        if (shellDefinition is not null && ValueProblem(shellDefinition, string.Join(',', request.Shells!)) is { } wrongShells) problems.Add(wrongShells);
        if (problems.Count > 0)
        {
            foreach (var problem in problems) progress.Report(new SetupProgress(problem, SetupProgressKind.Error));
            return WrongArguments;
        }

        var removedBefore = settings.RemovedComponents.ToList();
        var removed = ComponentRules.Removed(Catalog, removedBefore, with, without);
        if (!host.IsInstalled)
            foreach (var c in Catalog.Where(c => c.Id != ComponentRules.DashboardId && c.Flag is not null && !with.Contains(c.Flag) && (!c.Default || request.Headless && c.Id == ComponentRules.TrayId)))
                if (!removed.Contains(c.Id)) removed.Add(c.Id);
        settings.RemovedComponents = removed;
        settings.Source = request.Source ?? settings.Source;
        if (request.KubectlShell) settings.KubectlShell = true;
        if (shellDefinition is not null) ChooseShells(Picked(shellDefinition, string.Join(',', request.Shells!)), log);
        // The hosts read these from the file while they install.
        settings.Save();

        List<ComponentInfo> adds = [];
        List<ComponentInfo> removes = [];
        // A new install leaves out what it is asked to by itself; an existing one adds and removes after bringing the rest up to date.
        if (host.IsInstalled)
        {
            foreach (var c in Changed(with))
                if (removedBefore.Contains(c.Id) || await host.Installed(c.Id) is null) adds.Add(c);
            foreach (var c in Changed(without))
                if (await host.Installed(c.Id) is not null) removes.Add(c);
        }
        var installRequest = new InstallRequest(dashboard, request.Image, request.Silent, request.TrustHttps) { Without = removed, Tray = !removed.Contains(ComponentRules.TrayId) };
        var phases = host.InstallPlan(installRequest);
        List<string> plan =
        [
            .. phases,
            .. adds.Select(c => $"Adding {c.Title}"),
            .. removes.Select(c => $"Removing {c.Title}"),
            .. request.Start ? [Hosts.InstallPhases.StartingUp] : Array.Empty<string>(),
        ];
        var steps = plan.Count;
        var step = 1;

        progress.Report(new SetupProgress(plan[0], Step: step, Steps: steps) { Plan = plan });
        // A host's phase marker moves the steps on; one it did not plan, or one it entered already, is only a line.
        void InstallLog(string line)
        {
            if (Hosts.InstallPhases.ReadWarning(line) is { } warning) progress.Report(new SetupProgress(warning, SetupProgressKind.Warning));
            else if (Hosts.InstallPhases.Read(line) is not { } phase) log(line);
            else if (plan.IndexOf(phase, step - 1) is var at and >= 0 && at < phases.Count)
            {
                if (at + 1 == step) return;
                step = at + 1;
                progress.Report(new SetupProgress(phase, Step: step, Steps: steps));
            }
            else log(phase);
        }
        var reboot = await host.Install(InstallLog, installRequest);
        step = phases.Count;
        // Setup turns trusted HTTPS on through the file.
        settings.Reload();
        ct.ThrowIfCancellationRequested();
        foreach (var c in adds)
        {
            progress.Report(new SetupProgress($"Adding {c.Title}", Step: ++step, Steps: steps));
            // Removed earlier counts too: something else on the machine may answer for it meanwhile, such as a plugin of another package.
            if (removedBefore.Contains(c.Id) || await host.Installed(c.Id) is null) await host.SetComponent(log, c.Id, installed: true);
        }
        foreach (var c in removes)
        {
            progress.Report(new SetupProgress($"Removing {c.Title}", Step: ++step, Steps: steps));
            if (await host.Installed(c.Id) is not null) await host.SetComponent(log, c.Id, installed: false, request.RemoveData);
        }
        if (request.Start) progress.Report(new SetupProgress(Hosts.InstallPhases.StartingUp, Step: ++step, Steps: steps));
        ApplyShell(log);
        // The definitions are the user's: a setup run with sudo would tell the agent there are none.
        if (Environment.UserName != "root")
            try { await PushClusterWants(); }
            catch (InvalidOperationException e) { progress.Report(new SetupProgress(e.Message, SetupProgressKind.Warning)); }
        // Installing never fails halfway unnoticed: a step that quietly did nothing would otherwise report success.
        if (!reboot && !host.IsInstalled) throw new InvalidOperationException("Setup finished, but Dockyard is not installed");
        if (host.HasDashboard != dashboard)
            throw new InvalidOperationException(dashboard ? "The dashboard was not installed" : "The dashboard was not removed");
        if (request.Start && !reboot) host.StartApp();
        log(host.DoneMessage(reboot));
        return reboot ? RebootRequired : Ok;
    }

    // The dashboard and the tray go with the install itself rather than as components of their own.
    IEnumerable<ComponentInfo> Changed(IEnumerable<string> flags) =>
        flags.Where(f => f is not (DashboardFlag or TrayFlag)).Select(f => ComponentRules.ByFlag(Catalog, f)).OfType<ComponentInfo>();

    string FlagFor(string name) =>
        Catalog.FirstOrDefault(c => c.Flag is not null && string.Equals(c.Id, name, StringComparison.OrdinalIgnoreCase))?.Flag ?? name;

    // Components the host can leave working without Dockyard, such as its own copies of the tools and the engines.
    public IReadOnlyList<string> KeepableOnUninstall => host.KeepableOnUninstall;

    // keep: components, by id or flag, that stay installed and working; the rest of Dockyard goes.
    public async Task Uninstall(bool removeData, IProgress<SetupProgress> progress, bool silent = false, IReadOnlyCollection<string>? keep = null)
    {
        var log = Log(progress);
        ComponentInfo Named(string name) => Catalog.FirstOrDefault(c => string.Equals(c.Id, name, StringComparison.OrdinalIgnoreCase)) ?? ComponentRules.ByFlag(Catalog, name)
            ?? Catalog.FirstOrDefault(c => string.Equals(c.RequiredFlag, name, StringComparison.OrdinalIgnoreCase)) ?? Find(name);
        var kept = (keep ?? []).Select(name => Named(name).Id).Distinct().ToList();
        if (kept.FirstOrDefault(id => !host.KeepableOnUninstall.Contains(id)) is { } other)
            throw new ArgumentException($"{Find(other).Title} cannot stay without Dockyard here. It can keep: {string.Join(", ", host.KeepableOnUninstall.Select(id => Find(id) is var c ? c.Flag ?? c.RequiredFlag ?? id : id))}");
        var shells = Everywhere(shell.Available());
        foreach (var part in Enum.GetValues<ShellSetup.Part>().Where(p => !(p == ShellSetup.Part.Kubectl && kept.Contains(nameof(Component.Kubectl)))))
            shell.Apply(part, false, shells, log);
        var engines = Catalog.Where(c => c.Id is nameof(Component.Engine) or nameof(Component.LinuxEngine) && IsPresent(c.Id)).ToList();
        await host.Uninstall(log, removeData, silent, kept);
        if (kept.Count > 0) log($"Kept {string.Join(", ", kept.Select(id => Find(id).Title))}");
        log(Removed(removeData, [.. engines.Where(e => kept.Contains(e.Id)).Select(e => e.Title)], engines.Any(e => !kept.Contains(e.Id))));
    }

    // What became of the images and containers: a kept engine keeps its own whatever removeData says.
    internal static string Removed(bool removeData, IReadOnlyList<string> keptEngines, bool anEngineWent)
    {
        if (!removeData) return "Dockyard was removed. Images and containers were kept.";
        if (keptEngines.Count == 0) return "Dockyard was removed, with its images and containers.";
        var kept = $"{string.Join(" and ", keptEngines)} kept {(keptEngines.Count == 1 ? "its" : "their")} images and containers";
        return anEngineWent ? $"Dockyard was removed, with the images and containers of the engine that went. {kept}." : $"Dockyard was removed. {kept}.";
    }

    // Images, volumes and containers from Docker Desktop, or from the engine at from (unix://, npipe:// or tcp://).
    public async Task Import(IProgress<SetupProgress> progress, string? from = null)
    {
        var log = Log(progress);
        await host.Start(host.Engines[0].Id);
        await DockerDesktop.Import(from, host.ImportTarget, host.OwnSocket, log);
    }

    // For a kind cluster's cert-manager: an intermediate CA for the cluster, its key, then the root, as PEM. The root's key
    // never leaves this machine.
    public async Task<string> ClusterCa(string cluster)
    {
        if (!ClusterName().IsMatch(cluster)) throw new ArgumentException($"{cluster} is not a cluster name");
        settings.Reload();
        if (!settings.HttpsEnabled || await LocalCa.Load(host.CaDirectory, host.CaKeys) is not { } ca || !LocalCa.IsConstrainedRoot(ca.Certificate))
            throw new InvalidOperationException("Trusted HTTPS is off, so there is no certificate authority to issue from: turn on trusted HTTPS first");
        var issued = LocalCa.ClusterIntermediate(ca, cluster, DateTimeOffset.UtcNow);
        return issued.Certificate.TrimEnd() + "\n" + issued.Key.TrimEnd() + "\n" + ca.Certificate.TrimEnd() + "\n";
    }

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]*[a-z0-9])?$")]
    private static partial Regex ClusterName();

    // Checks the profiles afterwards: a profile that did not get a block (Controlled Folder Access, a read-only file) turns
    // its setting off again, so it never says on while k or dockctx does not work. Never into root's profile from a setup
    // run with sudo. Without wsl the chosen WSL distros are left as they are, so that nothing starts them.
    internal void ApplyShell(Action<string> log, bool wsl = true)
    {
        if (Environment.UserName == "root") return;
        var available = shell.Available();
        var chosen = ChosenShells(available).Where(id => wsl || !ShellSetup.IsWsl(id)).ToList();
        ApplyShell(ShellSetup.Part.Kubectl, settings.KubectlShell && !settings.RemovedComponents.Contains(nameof(Component.Kubectl)), available, chosen, () => settings.KubectlShell = false, log);
        ApplyShell(ShellSetup.Part.Dockctx, settings.Dockctx && !settings.RemovedComponents.Contains(nameof(Component.DockyardCli)), available, chosen, () => settings.Dockctx = false, log);
    }

    // On: into the chosen shells and out of the others on this computer. Off: out of those and the chosen WSL distros. A WSL
    // distro that is not chosen is never started to look.
    void ApplyShell(ShellSetup.Part part, bool enabled, IReadOnlyList<ShellSetup.Target> available, IReadOnlyList<string> chosen, Action turnOff, Action<string> log)
    {
        var into = enabled ? chosen.Where(id => ShellSetup.Carries(id, part)).ToList() : [];
        var outOf = available.Select(s => s.Id).Where(id => !ShellSetup.IsWsl(id)).Concat(enabled ? [] : chosen).Except(into).Distinct().ToList();
        if (into.Count > 0) shell.Apply(part, true, into, log);
        if (outOf.Count > 0) shell.Apply(part, false, outOf, log);
        if (!enabled) return;
        var missing = shell.Missing(part, into);
        if (missing.Count == 0) return;
        log($"{ShellSetup.Name(part)} could not be set up in {string.Join(" and ", missing)}, so the setting is off again");
        turnOff();
        settings.Save();
    }

    // The shells the user chose that are still here, or until they choose, the system's own and those with a profile.
    IReadOnlyList<string> ChosenShells(IReadOnlyList<ShellSetup.Target> available) => settings.Shells is { } chosen
        ? available.Where(s => chosen.Contains(s.Id, StringComparer.OrdinalIgnoreCase)).Select(s => s.Id).ToList()
        : available.Where(s => s.Default).Select(s => s.Id).ToList();

    IReadOnlyList<string> Everywhere(IReadOnlyList<ShellSetup.Target> available) =>
        available.Select(s => s.Id).Where(id => !ShellSetup.IsWsl(id)).Concat(ChosenShells(available)).Distinct().ToList();

    // The blocks come out of the shells no longer chosen at once; the chosen ones get theirs from the next ApplyShell.
    void ChooseShells(IReadOnlyList<string> picked, Action<string> log)
    {
        var dropped = ChosenShells(shell.Available()).Except(picked, StringComparer.OrdinalIgnoreCase).ToList();
        settings.Shells = [.. picked];
        settings.Save();
        if (dropped.Count == 0 || Environment.UserName == "root") return;
        foreach (var part in Enum.GetValues<ShellSetup.Part>()) shell.Apply(part, false, dropped, log);
    }

    static Action<string> Log(IProgress<SetupProgress> progress) => line => progress.Report(new SetupProgress(line));

    // Dockyard's own release files from this folder instead of downloading them, unchecked.
    public static string? LocalAssets { get => Updates.LocalAssets; set => Updates.LocalAssets = value; }
    internal bool RunsFromInstallLocation => host.RunsFromInstallLocation;
    // Dockyard itself: the row whose update replaces the running program, and whose version is what is installed.
    public string SelfId => host.SelfComponent;
    internal void StartApp() => host.StartApp();
}
