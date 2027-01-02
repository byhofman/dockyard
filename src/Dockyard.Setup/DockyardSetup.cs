using System.Diagnostics;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Dockyard.Core;
using Dockyard.Engine;
using Dockyard.Engine.Transport;
using Dockyard.Hosts;
using Dockyard.Kind;

namespace Dockyard.Setup;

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
    readonly ConcurrentDictionary<Component, (Release? Release, SemVer? Target)> newest = new();

    internal DockyardSetup(IEngineHost host, Settings settings, ShellProfiles? shell = null)
    {
        this.host = host;
        this.settings = settings;
        this.shell = shell ?? ShellProfiles.User;
        Duties = new BackgroundDuties(this, host, settings);
        ClusterAgent = () => AgentClient.For(DockerEndpoint.Parse(host.Engines[0].Endpoint));
    }

    // localAssets: the folder --assets names, which Dockyard's own files come from instead of a download, unchecked.
    public static DockyardSetup ForThisMachine(string? localAssets = null) => new(HostFactory.Create(localAssets), Settings.Load());

    // For an app's command-line run, which does every step itself: nothing of it stays running for a step to replace.
    public static DockyardSetup ForCommandLine(string? localAssets = null) => new(HostFactory.Create(localAssets), Settings.Load()) { Caller = null };

    // Where a failure setup did not expect is written in full; what it reports says where.
    internal ErrorLog Errors { get; init; } = ErrorLog.For("setup");

    // Dockyard itself is being replaced, and the process that asked should exit.
    public event Action? ExitRequested;

    // A step this program runs for another copy of Dockyard and exits: the elevated half of an install, which Windows starts
    // with --machine-*.
    public static bool IsWorker(string[] args) => OperatingSystem.IsWindows() && Elevation.IsWorker(args);
    public static int RunWorker(string[] args) =>
        OperatingSystem.IsWindows() ? ElevatedWorker.Run(args) : throw new PlatformNotSupportedException("The elevated step is for Windows");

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

    // The engines this computer has, in the host's order: one that is a component counts once it is installed.
    public IReadOnlyList<EngineInfo> InstalledEngines() => host.Engines.Where(e => e.Component is not { } id || IsPresent(id)).ToList();

    // What the engine itself wrote, such as the VM's console on a Mac; none on Linux, where the system keeps its log.
    public static IReadOnlyList<EngineLogFile> EngineLogFiles() =>
        OperatingSystem.IsMacOS() ? EngineLogs.OnMac(Path.GetDirectoryName(MacLayout.HostLog)!)
        : OperatingSystem.IsWindows() ? EngineLogs.Host(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dockyard", "host.log"))
        : [];

    public Task<bool> IsRunning(string id) => host.IsRunning(Engine(id).Engine);

    // Outside the tray, which holds the Linux engine's relay on Windows, an engine runs when its endpoint answers.
    public async Task<bool> IsAnswering(string id)
    {
        var engine = Engine(id);
        if (await host.IsRunning(engine.Engine)) return true;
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
    public string ActiveEngine() => EngineIds.Name(host.ActiveEngine());

    // Its version and containers as the engine itself reports them, when it answers.
    public async Task<EngineStatus> Status(string id)
    {
        var engine = Engine(id);
        var recovery = await host.Recovery(engine.Engine);
        if (!await IsAnswering(engine.Id)) return new(false, null, null, null, null, recovery);
        try
        {
            using var client = new Dockyard.Engine.DockerClient(Dockyard.Engine.Transport.DockerEndpoint.Parse(engine.Endpoint));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var version = await client.VersionAsync(timeout.Token);
            var containers = await client.ListContainersAsync(all: true, timeout.Token);
            return new(true, version.Version, $"{version.Os}/{version.Arch}", containers.Count, containers.Count(c => c.State == "running"), recovery);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or TimeoutException or Dockyard.Engine.EngineUnavailableException)
        {
            return new(true, null, null, null, null, recovery);
        }
    }

    public Task<EngineRecovery?> Recovery(string id) => host.Recovery(Engine(id).Engine);

    // What the last check by any app found to have an update, less what was updated since; null before any check.
    public IReadOnlySet<string>? KnownUpdates() => UpdateState.Read(settings.Folder);

    // What a step this app handed over and closed for ended with, once.
    public HandedOverResult? TakeHandedOver() => HandedOver.Take(settings.Folder);
    public Task StartEngine(string id) => StartEngine(Engine(id).Engine);
    public Task StartEngine(EngineId engine) => host.Start(Engine(engine).Engine);
    public Task StopEngine(string id) => host.Stop(Engine(id).Engine);
    public Task StopEngine(EngineId engine) => host.Stop(Engine(engine).Engine);
    public Task<EngineStatus> Status(EngineId engine) => Status(Engine(engine).Id);

    // Starts it and makes it docker's context, and stops the others when the setting says so.
    public Task UseEngine(string id) => UseEngine(Engine(id).Engine);

    public async Task UseEngine(EngineId id)
    {
        var engine = Engine(id);
        await host.Start(engine.Engine);
        await host.UseContext(engine.Engine);
        if (settings.StopOtherOnSwitch)
            foreach (var other in host.Engines.Where(e => e.Engine != engine.Engine)) await host.Stop(other.Engine);
    }

    // The docker context kind and the clusters use.
    public string LinuxContext => Engine(EngineId.Linux).Context;

    EngineInfo Engine(string id) => host.Engines.FirstOrDefault(e => e.Id == id)
        ?? throw new ArgumentException($"No engine {id} here. Engines: {string.Join(", ", host.Engines.Select(e => e.Id))}");

    EngineInfo Engine(EngineId id) => host.Engines.FirstOrDefault(e => e.Engine == id)
        ?? throw new ArgumentException($"No {EngineIds.Name(id)} engine here. Engines: {string.Join(", ", host.Engines.Select(e => e.Id))}");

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

    // Removed on purpose, as settings.json names them.
    IReadOnlySet<Component> RemovedComponents => ComponentIds.FindAll(Catalog, settings.RemovedComponents);

    // The components that are an engine: removing one, or uninstalling, can take its images and containers along.
    IReadOnlySet<Component> EngineComponents => host.Engines.Select(e => e.Component).OfType<Component>().ToHashSet();

    public Task UpdateAvailable(IReadOnlyList<UpdateStatus> checks, IProgress<SetupProgress> progress)
    {
        var ids = checks.Where(c => c.Row.CanUpdate).Select(c => c.Row.Id).ToList();
        return ids.Count == 0 ? Task.CompletedTask : Update(ids, progress);
    }

    internal sealed record ComponentCheck(Component Component, ComponentRow Row, bool IsPresent, string? Error, bool CouldNotCheck, Release? Latest = null)
    {
        public SemVer? Installed { get; init; }
    }

    // ids null checks everything, which the update checks count as a check. skipStoppedEngines: a component whose check
    // would start a stopped engine, such as the WSL distro, is left out.
    internal async Task<IReadOnlyList<ComponentCheck>> Check(IReadOnlyCollection<Component>? ids, bool skipStoppedEngines, CancellationToken ct)
    {
        List<ComponentInfo> targets = [];
        // Dockyard's own parts are judged as one step, so one of them alone is looked at with the others.
        var together = ids is not null && ids.Any(VersionRules.Parts.Contains) ? VersionRules.Parts : [];
        foreach (var c in Catalog.Where(c => ids is null || ids.Contains(c.Id)))
            if (!skipStoppedEngines || c.CheckNeedsEngine is not { } needs || await host.IsRunning(needs)) targets.Add(c);
        foreach (var c in Catalog.Where(c => together.Contains(c.Id) && !ids!.Contains(c.Id)))
            if (c.CheckNeedsEngine is not { } needs || await host.IsRunning(needs)) targets.Add(c);
        IReadOnlyList<ComponentCheck> checks = await Task.WhenAll(targets.Select(c => Task.Run(() => CheckOne(c), ct)));
        foreach (var check in checks.Where(c => c.Error is null)) newest[check.Component] = (check.Latest, HeldAt(check.Component));
        checks = await HoldBack(checks);
        if (together.Count > 0) checks = checks.Where(c => ids!.Contains(c.Component)).ToList();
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
            present = PresentByFiles(c.Id) ?? installed is not null;
            var latest = await host.Latest(c.Id);
            return new ComponentCheck(c.Id, Row(c, present, installed, latest, source, WaitsUntil(c, installed, latest)), present, null, false, latest) { Installed = installed };
        }
        catch (Exception e)
        {
            var error = Errors.Explain(e, $"checking {c.Name}");
            return new ComponentCheck(c.Id, Row(c, present, installed, null, source) with { CheckError = error }, present, error, e is HttpRequestException http && Downloads.IsRateLimited(http)) { Installed = installed };
        }
    }

    // Without a check: by its files where ComponentRules says so, otherwise by what the settings say was removed on purpose.
    internal bool IsPresent(Component id) => PresentByFiles(id) ?? !RemovedComponents.Contains(id);

    bool? PresentByFiles(Component id) => ComponentRules.PresentByFiles(id) ? host.HasDashboard : null;

    internal string? Flag(Component id) => Catalog.FirstOrDefault(c => c.Id == id)?.Flag;

    // A newer release is offered once it has been known for the cooldown; a version the user holds a tool at is their own choice.
    DateTime? WaitsUntil(ComponentInfo c, SemVer? installed, Release? latest) =>
        installed is null || latest is null || latest.Version <= installed || IsHeldAt(c.Id, latest.Version) ? null
        : SeenReleases.ReadyOn(settings.Folder, ComponentIds.Name(c.Id), latest.Version, settings.UpdateCooldownDays, DateTime.UtcNow);

    ComponentRow Row(ComponentInfo c, bool present, SemVer? installed, Release? latest, string? source, DateTime? waitsUntil = null) => new(
        c.Name,
        c.Title,
        c.Id is Component.DockyardCli or Component.Tray or Component.Dashboard or Component.DockyardEngine ? "Dockyard" : Tools.Standalone.Any(t => t.Id == c.Id) ? "Kubernetes" : "Docker",
        installed?.ToString(),
        latest?.Version.ToString(),
        source ?? (Tools.Find(c.Id) is not null && settings.Source == ToolSource.PackageManager ? global::Dockyard.Setup.SettingDefinitions.PackageManager : global::Dockyard.Setup.SettingDefinitions.DockyardSource),
        c.RequiredBecause,
        c.Note,
        c.Flag,
        CanAdd: host.IsInstalled && c.IsOptional && !present,
        // Dockyard itself goes by Uninstall, which takes everything else along.
        CanRemove: host.IsInstalled && c.IsOptional && present && c.Id != host.SelfComponent && WhyNotRemovable(c.Id) is null,
        CanUpdate: installed is not null && latest is not null && (latest.Version > installed && waitsUntil is null || latest.Version != installed && IsHeldAt(c.Id, latest.Version)))
    { UsedBy = UsersOf(c.Id), Uses = ComponentRelations.NeedsOf(Catalog, c.Id).Select(n => n.Title).ToList(),
      Previous = installed is null || host.NoVersionBecause(c.Id) is not null ? null : Previous(c.Id, installed),
      WaitsUntil = waitsUntil, NoVersionBecause = host.NoVersionBecause(c.Id),
      Target = HeldAt(c.Id)?.ToString(), HasData = c.IsEngine, HoldsContainers = EngineComponents.Contains(c.Id), Default = host.IsInstalled ? present : c.Default, Name = Name(c) };

    IReadOnlyList<string> UsersOf(Component id) =>
        [.. ComponentRelations.UsersOf(Catalog, id).Where(u => IsPresent(u.Id)).Select(u => u.Title), .. ComponentRelations.FeaturesOn(id)];

    // The latest the check found is the version the component is held at, which a newer installed one moves to as well.
    bool IsHeldAt(Component id, SemVer latest) => HeldAt(id) == latest;

    // As settings.json has it now: the command and the dashboard each set it, and the releases are looked up by it.
    SemVer? HeldAt(Component id) => TargetVersions.Of(settings.OnDisk(), id);

    // The version a component is held at, null when it follows the newest.
    public string? TargetVersion(string name) => HeldAt(Find(name).Id)?.ToString();

    // Holds a component at a version, which updates move it to and leave it at; null or "latest" lets it follow the newest
    // again. Where its source has one version only, it refuses and says so.
    public async Task SetTargetVersion(string name, string? version)
    {
        var component = Find(name);
        var key = ComponentIds.Name(component.Id);
        settings.Reload();
        if (version is null || version.Equals("latest", StringComparison.OrdinalIgnoreCase)) settings.TargetVersions.Remove(key);
        else
        {
            if (host.NoVersionBecause(component.Id) is { } why) throw new InvalidOperationException($"No version of {component.Title} can be chosen here. {why}");
            if (TargetVersions.Exact(version) is not { } chosen) throw new ArgumentException($"{version} is not a version; give it as 1.2.3, or latest");
            if (chosen.IsPrerelease && Tools.Find(component.Id) is not null) throw new ArgumentException($"A prerelease of {component.Title} cannot be chosen");
            if (!await host.HasVersion(component.Id, chosen)) throw new InvalidOperationException($"There is no release {chosen} of {component.Title}");
            settings.TargetVersions[key] = chosen.ToString();
        }
        settings.Save();
    }

    string? WhyNotRemovable(Component id) =>
        ComponentRules.WhyNotRemovable(Catalog, id, Catalog.Where(c => IsPresent(c.Id)).Select(c => c.Id).ToHashSet());

    // A component by its name or its flag, as the command line and the rows name it.
    ComponentInfo Find(string name) =>
        Catalog.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? ComponentRules.ByFlag(Catalog, name)
        ?? Catalog.FirstOrDefault(c => string.Equals(c.RequiredFlag, name, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"There is no {name} here. Components: {string.Join(", ", Catalog.Select(Name))}");

    ComponentInfo Find(Component id) => Catalog.First(c => c.Id == id);

    static string Name(ComponentInfo c) => c.Flag ?? c.RequiredFlag ?? c.Name;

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
        if (UsersOf(component.Id) is { Count: > 0 } users) progress.Report(new SetupProgress($"Without {component.Title} these stop working: {string.Join(", ", users)}", SetupProgressKind.Warning));
        return Change(component, installed: false, removeData, progress);
    }

    async Task Change(ComponentInfo component, bool installed, bool removeData, IProgress<SetupProgress> progress)
    {
        var log = Log(progress);
        progress.Report(new SetupProgress($"{(installed ? "Adding" : "Removing")} {component.Title}", Step: 1, Steps: 1));
        if (HandsOver(component.Id))
        {
            await HandOver(log, ["component", installed ? "add" : "remove", component.Flag ?? component.Name, .. removeData ? ["--remove-data"] : Array.Empty<string>()], [component.Id],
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
        // The newest was added, which the parts already here can be behind.
        if (installed && VersionRules.Parts.Contains(component.Id))
            foreach (var broken in VersionRules.Breaks(await Facts()).Where(b => b.Movers.Concat(b.Others).Contains(component.Id)))
                progress.Report(new SetupProgress($"{broken.Text}. Updating brings them together", SetupProgressKind.Warning));
        if (ComponentRules.PresentByFiles(component.Id)) return;
        if (installed) settings.RemovedComponents.Remove(component.Name);
        else if (!settings.RemovedComponents.Contains(component.Name)) settings.RemovedComponents.Add(component.Name);
        settings.Save();
        if (component.Id is Component.Kubectl or Component.DockyardCli) ApplyShell(log);
    }

    // The processes that would make an update of these components fail, which Windows does not let winget replace the files
    // of: none anywhere else, and none for a tool Dockyard downloaded itself. ids null is every component with an update.
    public async Task<IReadOnlyList<LockingProcess>> LockingProcesses(IReadOnlyList<string>? ids)
    {
        if (!OperatingSystem.IsWindows()) return [];
        var components = ids is null
            ? (await Check(null, skipStoppedEngines: false, CancellationToken.None)).Where(c => c.Row.CanUpdate).Select(c => c.Component)
            : ids.Select(i => Find(i).Id);
        var tools = components.Select(Tools.Find).OfType<CliTool>().ToList();
        return tools.Count == 0 || settings.Source != ToolSource.PackageManager ? [] : await ToolLocks.Find(ProcessRunner.Instance, tools);
    }

    public Task StopProcesses(IReadOnlyList<LockingProcess> processes) => Task.Run(() => ToolLocks.Stop(processes));

    // ids null updates everything the index has a newer release of.
    public async Task Update(IReadOnlyList<string>? ids, IProgress<SetupProgress> progress)
    {
        var log = Log(progress);
        List<(Component Component, Release? Release)> items = [];
        if (ids is null)
            items.AddRange((await Check(null, skipStoppedEngines: false, CancellationToken.None)).Where(c => c.Row.CanUpdate).Select(c => (c.Component, c.Latest)));
        else
            foreach (var component in ids.Select(Find).DistinctBy(c => c.Id))
            {
                // A version chosen since the check, here or with the command, makes what it found out of date.
                var release = await Latest(component.Id);
                if (release is not null && IsHeldAt(component.Id, release.Version) && await host.Installed(component.Id) == release.Version)
                    log($"{component.Title} is at {release.Version}, the version chosen for it");
                else items.Add((component.Id, release));
            }
        if (items.Count == 0)
        {
            log("Everything is up to date");
            return;
        }
        if (ids is not null) items = await Together(items, log);
        // Dockyard itself last: the command that does the rest is what it replaces.
        items = [.. items.OrderBy(i => i.Component == host.SelfComponent)];
        progress.Report(new SetupProgress($"Updating {string.Join(", ", items.Select(i => Find(i.Component).Title))}", Step: 1, Steps: 1));
        var mine = items.Where(i => HandsOver(i.Component, update: true)).ToList();
        var here = items.Except(mine).ToList();
        if (here.Count > 0)
        {
            var dashboardWasOpen = DashboardOpen();
            var before = await InstalledOf(here.Select(i => i.Component));
            bool exits;
            try { exits = await host.Update(log, here); }
            catch
            {
                // What did move before it failed can still go back.
                await Moved(here, before, exits: false, _ => { });
                throw;
            }
            var moved = await Moved(here, before, exits, log);
            UpdateState.Updated(settings.Folder, moved.Select(ComponentIds.Name));
            ReopenDashboard(dashboardWasOpen);
            if (exits) ExitRequested?.Invoke();
        }
        if (mine.Count > 0) await HandOver(log, ["update", .. mine.Select(i => ComponentIds.Name(i.Component))], mine.Select(i => i.Component).ToList(),
            $"Updated {string.Join(" and ", mine.Select(i => Find(i.Component).Title))}");
    }

    // Whether this user's dashboard has its window up. A run the dashboard handed over leaves opening it again to HandedOver.
    internal Func<bool> DashboardOpen { get; init; } = () => !HandedOver.Reopens && Dockyard.Shared.LocalPipe.Exists(Dockyard.Shared.LocalPipe.DashboardName);

    // Setup closes a running dashboard to replace it; one that was open comes back.
    void ReopenDashboard(bool wasOpen)
    {
        if (wasOpen && host.HasDashboard && !DashboardOpen()) host.StartDashboard();
    }

    // Which of Dockyard's own apps this process is, null for a command-line run. An app does not change itself or replace
    // Dockyard: that step would stop or overwrite it halfway, so a command-line run of an installed app does it. Updating
    // the CLI goes there too, so that the CLI replaces itself.
    internal Component? Caller { get; init; } = ThisApp.Caller(ThisApp.Current);
    internal Func<string, IReadOnlyList<string>, Reopen?, Action<string>, Task<int>> HandOff { get; init; } = StartCommand;
    internal Func<string, bool> AppExists { get; init; } = File.Exists;

    bool ReplacesDockyard(Component id, bool update) => id == host.SelfComponent || update && id == Component.DockyardCli;
    bool HandsOver(Component id, bool update = false) => Caller is not null && (id == Caller || ReplacesDockyard(id, update));

    // A dashboard that closes for the step is opened again when it is done, and shows the result; one the step removes is
    // not. An app that stays waits for the step, so that what it shows afterwards is what the step left.
    async Task HandOver(Action<string> log, IReadOnlyList<string> args, IReadOnlyList<Component> ids, string done)
    {
        var running = Caller == Component.Dashboard ? RunningApp.Dashboard : RunningApp.Tray;
        var removesRunning = args is ["component", "remove", ..] && ids.Contains(Caller!.Value);
        var (app, exe) = ThisApp.HandOffTarget(running, removesRunning, AppExists, host.CliExe, host.DashboardExe);
        var command = SetupArguments.ForApp(app, args);
        var exits = ids.Any(id => id == Caller || ReplacesDockyard(id, update: true) && host.SelfUpdateStops(Caller!.Value));
        var reopen = exits && running == RunningApp.Dashboard && !removesRunning && host.DashboardExe is { } dashboard ? new Reopen(dashboard, done) : null;
        var line = $"{(app == RunningApp.Cli ? "dockyard" : Paths.DashboardProcess)} {string.Join(' ', command)}";
        if (exits)
        {
            // It fails before its first wait when the step could not be started: this app then stays.
            var handed = HandOff(exe, command, reopen, log);
            if (handed.IsFaulted) throw new InvalidOperationException($"{line} could not be started, so nothing was changed", handed.Exception!.InnerException);
            log($"{line} finishes this, and this app closes so that it can");
            ExitRequested?.Invoke();
            return;
        }
        log($"{line} finishes this");
        var code = await HandOff(exe, command, null, log);
        if (code != Ok) throw new InvalidOperationException($"{line} did not finish (exit code {code})");
    }

    // Detached, with its output in a log: the app that started it can be gone before it is done. One that waits gets the
    // lines it wrote.
    static async Task<int> StartCommand(string exe, IReadOnlyList<string> args, Reopen? reopen, Action<string> output)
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
        var from = File.Exists(log) ? new FileInfo(log).Length : 0;
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {exe}");
        await process.WaitForExitAsync();
        foreach (var written in LinesFrom(log, from)) output(written);
        return process.ExitCode;
    }

    static IEnumerable<string> LinesFrom(string file, long offset)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Seek(Math.Min(offset, stream.Length), SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(l => l.Length > 0).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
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
        // Setup brings a running engine's agent up to date, so an older one means this Dockyard's setup has not run on the
        // engine yet, as after an update of the app alone.
        catch (InvalidOperationException e) when (e.Message == "unknown request")
        {
            throw new InvalidOperationException("The Linux engine still runs the agent of an earlier Dockyard, which knows nothing of clusters: this Dockyard's setup has not run on it yet. "
                + "Run dockyard setup, which brings the engine's part up to date, and try again.", e);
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
            progress.Report(new SetupProgress(Errors.Explain(ex, "setup"), SetupProgressKind.Error));
            return Failed;
        }
    }

    async Task<int> Apply(SetupRequest request, IProgress<SetupProgress> progress, CancellationToken ct)
    {
        var log = Log(progress);
        if (request.Resume) return await Resume(request, progress, log);

        settings.Reload();
        var removedBefore = RemovedComponents.ToList();
        var plan = SetupPlan.For(Catalog, request.With, request.Without, request.Headless, host.IsInstalled, host.HasDashboard, removedBefore);
        var shellDefinition = request.Shells is null ? null : Definition(global::Dockyard.Setup.SettingDefinitions.Shells);
        string? wrongShells = shellDefinition is null ? null : ValueProblem(shellDefinition, string.Join(',', request.Shells!));
        if (plan.Problems.Count > 0 || wrongShells is not null)
        {
            foreach (var problem in plan.Problems.Append(wrongShells).OfType<string>()) progress.Report(new SetupProgress(problem, SetupProgressKind.Error));
            return WrongArguments;
        }

        SaveChoices(request, plan, shellDefinition, log);
        var adds = await Where(plan.Adds, c => SetupPlan.NeedsAdding(c, removedBefore, host.Installed));
        var removes = await Where(plan.Removes, c => SetupPlan.NeedsRemoving(c, host.Installed));
        var installRequest = new InstallRequest(plan.Dashboard, request.Image, request.Silent, request.TrustHttps) { Without = plan.Removed, Tray = !plan.Removed.Contains(Component.Tray) };
        var phases = host.InstallPlan(installRequest);
        var steps = new SetupSteps(SetupPlan.Steps(phases, adds, removes, request.Start), phases.Count, progress, log);

        var dashboardWasOpen = DashboardOpen();
        var reboot = await host.Install(steps.InstallLog, installRequest);
        steps.PhasesDone();
        // Setup turns trusted HTTPS on through the file.
        settings.Reload();
        ct.ThrowIfCancellationRequested();
        foreach (var c in adds)
        {
            steps.Next($"Adding {c.Title}");
            if (await SetupPlan.NeedsAdding(c, removedBefore, host.Installed)) await host.SetComponent(log, c.Id, installed: true);
        }
        foreach (var c in removes)
        {
            steps.Next($"Removing {c.Title}");
            if (await SetupPlan.NeedsRemoving(c, host.Installed)) await host.SetComponent(log, c.Id, installed: false, request.RemoveData);
        }
        if (request.Start) steps.Next(InstallPhases.StartingUp);
        await Finish(progress, log);
        if (SetupPlan.Unfinished(reboot, host.IsInstalled, host.HasDashboard, plan.Dashboard) is { } unfinished) throw new InvalidOperationException(unfinished);
        if (request.Start && !reboot)
        {
            host.StartApp();
            ReopenDashboard(dashboardWasOpen);
        }
        log(host.DoneMessage(reboot));
        return reboot ? RebootRequired : Ok;
    }

    async Task<int> Resume(SetupRequest request, IProgress<SetupProgress> progress, Action<string> log)
    {
        progress.Report(new SetupProgress("Finishing the setup", Step: 1, Steps: 1));
        await host.Resume(log);
        if (request.Start) host.StartApp();
        log(host.DoneMessage(reboot: false));
        return Ok;
    }

    // The hosts read these from the file while they install.
    void SaveChoices(SetupRequest request, SetupPlan plan, SettingDefinition? shellDefinition, Action<string> log)
    {
        settings.RemovedComponents = SetupPlan.RemovedSetting(Catalog, plan.Removed, settings.RemovedComponents);
        settings.Source = request.Source ?? settings.Source;
        if (request.KubectlShell) settings.KubectlShell = true;
        if (shellDefinition is not null) ChooseShells(Picked(shellDefinition, string.Join(',', request.Shells!)), log);
        settings.Save();
    }

    static async Task<List<ComponentInfo>> Where(IEnumerable<ComponentInfo> components, Func<ComponentInfo, Task<bool>> keep)
    {
        List<ComponentInfo> kept = [];
        foreach (var c in components)
            if (await keep(c)) kept.Add(c);
        return kept;
    }

    async Task Finish(IProgress<SetupProgress> progress, Action<string> log)
    {
        ApplyShell(log);
        // The definitions are the user's: a setup run with sudo would tell the agent there are none.
        if (Environment.UserName != "root")
            try { await PushClusterWants(); }
            catch (InvalidOperationException e) { progress.Report(new SetupProgress(e.Message, SetupProgressKind.Warning)); }
    }

    // Components the host can leave working without Dockyard, such as its own copies of the tools and the engines.
    public IReadOnlyList<string> KeepableOnUninstall => [.. host.KeepableOnUninstall.Select(ComponentIds.Name)];

    // keep: components, by id or flag, that stay installed and working; the rest of Dockyard goes.
    public async Task Uninstall(bool removeData, IProgress<SetupProgress> progress, bool silent = false, IReadOnlyCollection<string>? keep = null)
    {
        var log = Log(progress);
        ComponentInfo Named(string name) => Catalog.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) ?? ComponentRules.ByFlag(Catalog, name)
            ?? Catalog.FirstOrDefault(c => string.Equals(c.RequiredFlag, name, StringComparison.OrdinalIgnoreCase)) ?? Find(name);
        var kept = (keep ?? []).Select(name => Named(name).Id).Distinct().ToList();
        if (kept.Where(id => !host.KeepableOnUninstall.Contains(id)).Cast<Component?>().FirstOrDefault() is { } other)
            throw new ArgumentException($"{Find(other).Title} cannot stay without Dockyard here. It can keep: {string.Join(", ", host.KeepableOnUninstall.Select(id => Find(id) is var c ? c.Flag ?? c.RequiredFlag ?? c.Name : ComponentIds.Name(id)))}");
        var shells = Everywhere(shell.Available());
        foreach (var part in Enum.GetValues<ShellSetup.Part>().Where(p => !(p == ShellSetup.Part.Kubectl && kept.Contains(Component.Kubectl))))
            shell.Remove(part, shells, log);
        var engines = Catalog.Where(c => EngineComponents.Contains(c.Id) && IsPresent(c.Id)).ToList();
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
        await host.Start(host.Engines[0].Engine);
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
        ApplyShell(ShellSetup.Part.Kubectl, settings.KubectlShell && !RemovedComponents.Contains(Component.Kubectl), available, chosen, () => settings.KubectlShell = false, log);
        ApplyShell(ShellSetup.Part.Dockctx, settings.Dockctx && !RemovedComponents.Contains(Component.DockyardCli), available, chosen, () => settings.Dockctx = false, log);
    }

    // On: into the chosen shells and out of the others on this computer. Off: out of those and the chosen WSL distros. A WSL
    // distro that is not chosen is never started to look.
    void ApplyShell(ShellSetup.Part part, bool enabled, IReadOnlyList<ShellSetup.Target> available, IReadOnlyList<string> chosen, Action turnOff, Action<string> log)
    {
        var into = enabled ? chosen.Where(id => ShellSetup.Carries(id, part)).ToList() : [];
        var outOf = available.Select(s => s.Id).Where(id => !ShellSetup.IsWsl(id)).Concat(enabled ? [] : chosen).Except(into).Distinct().ToList();
        if (into.Count > 0) shell.Add(part, into, log);
        if (outOf.Count > 0) shell.Remove(part, outOf, log);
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
        foreach (var part in Enum.GetValues<ShellSetup.Part>()) shell.Remove(part, dropped, log);
    }

    static Action<string> Log(IProgress<SetupProgress> progress) => line => progress.Report(new SetupProgress(line));

    internal bool RunsFromInstallLocation => host.RunsFromInstallLocation;
    // Dockyard itself: the row whose update replaces the running program, and whose version is what is installed.
    public string SelfId => ComponentIds.Name(host.SelfComponent);
    internal void StartApp() => host.StartApp();
}
