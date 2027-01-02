using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

sealed class FakeHost : IEngineHost
{
    public bool Installed { get; set; }
    public bool Dashboard { get; set; }
    public bool RebootNeeded { get; set; }
    public Exception? Failure { get; set; }
    public Exception? FailureOnSetComponent { get; set; }
    public bool IgnoresDashboard { get; set; }
    public Component SelfComponent { get; set; } = Component.DockyardCli;
    public bool SelfUpdateStopsApps { get; set; } = true;
    public bool SelfUpdateStops(Component app) => SelfUpdateStopsApps;
    public Version Newest { get; set; } = new(1, 0, 0);
    public List<string> Calls { get; } = [];
    public List<InstallRequest> Requests { get; } = [];

    public IReadOnlyList<EngineInfo> EngineTable { get; init; } = [new(EngineId.Linux, "Linux", "Linux containers", "", "ctx", "unix:///x")];
    public IReadOnlyList<EngineInfo> Engines => EngineTable;
    public IReadOnlyList<ComponentInfo> Components { get; init; } = [new(Component.DockyardCli, "Dockyard CLI"), new(Component.Tray, "Dockyard tray", Flag: "tray"), new(Component.Dashboard, "Dashboard", Flag: "dashboard")];
    public HashSet<Component> Missing { get; } = [];
    public Dictionary<EngineId, string> EngineFiles { get; } = [];
    public List<EngineId> EngineReads { get; } = [];
    public List<(EngineId Engine, string Json)> EngineWrites { get; } = [];
    public Task<string?> ReadEngineSettings(EngineId engine)
    {
        EngineReads.Add(engine);
        return Task.FromResult(EngineFiles.GetValueOrDefault(engine));
    }
    public Task ApplyEngineSettings(Action<string> log, EngineId engine, string json)
    {
        EngineWrites.Add((engine, json));
        return Task.CompletedTask;
    }
    public bool IsInstalled => Installed;
    public bool RunsFromInstallLocation => false;
    public bool HasDashboard => Dashboard;
    public bool? UninstalledSilently { get; private set; }
    public string? DashboardExe { get; set; }
    public string CliExe { get; set; } = Paths.DockyardCliExe;
    // The certificate authority goes in a folder of the test's own, never the user's.
    public string CaDirectory { get; } = Path.Combine(Path.GetTempPath(), "dockyard-tests-ca-" + Guid.NewGuid().ToString("N"));
    public ICaKeyStore? Keys { get; set; }
    public ICaKeyStore CaKeys => Keys ?? new FileCaKey(CaDirectory);
    public Exception? TrustFailure { get; set; }
    public Task<bool> TrustCa(Action<string> log, string certificateFile, bool silent) => TrustFailure is { } failure ? Task.FromException<bool>(failure) : Task.FromResult(true);
    public string DomainCaRoot => CaDirectory + "-domains";
    public Task<bool> DeclareDomain(Action<string> log, string domain, string certificateFile)
    {
        if (TrustFailure is { } failure) return Task.FromException<bool>(failure);
        Calls.Add($"declare {domain} {(LocalCa.IsDomainRoot(File.ReadAllText(certificateFile), domain) ? "constrained" : "unconstrained")}");
        return Task.FromResult(true);
    }
    public Task RemoveDomain(Action<string> log, string domain, string certificateFile, bool silent)
    {
        Calls.Add($"remove-domain {domain}");
        return Task.CompletedTask;
    }

    public Func<EngineId, Task<bool>>? Running { get; set; }
    public Task<bool> IsRunning(EngineId engine) => Running?.Invoke(engine) ?? Task.FromResult(false);
    public EngineRecovery? Recovered { get; set; }
    public Task<EngineRecovery?> Recovery(EngineId engine) => Task.FromResult(Recovered);
    public Action<EngineId>? StartedEngine { get; set; }
    public Task Start(EngineId engine)
    {
        StartedEngine?.Invoke(engine);
        return Task.CompletedTask;
    }
    public Task Stop(EngineId engine) => Task.CompletedTask;
    public EngineId ActiveEngine() => EngineId.Linux;
    public Task UseContext(EngineId engine) => Task.CompletedTask;
    public string? NoVersion { get; set; }
    public string? NoVersionBecause(Component component) => NoVersion;
    public HashSet<string> NoSuchVersions { get; } = [];
    public Task<bool> HasVersion(Component component, SemVer version) => Task.FromResult(!NoSuchVersions.Contains(version.ToString()));
    Task<SemVer?> IEngineHost.Installed(Component component) => Task.FromResult<SemVer?>(Installed && !Missing.Contains(component) ? Versions.GetValueOrDefault(component, new(1, 0, 0)) : null);
    // What is installed of a component, 1.0.0 until an update moved it.
    public Dictionary<Component, SemVer> Versions { get; } = [];
    public HashSet<Component> StaysWhereItIs { get; } = [];
    // An update gets this far and then fails.
    public Component? FailsAt { get; set; }
    public Dictionary<Component, Dictionary<string, SemVer>> RequiresOf { get; } = [];

    public Task<bool> SetComponent(Action<string> log, Component component, bool installed, bool removeData = false)
    {
        if (component == Component.Dashboard) return SetDashboard(log, installed);
        if (FailureOnSetComponent is not null) throw FailureOnSetComponent;
        Calls.Add($"{(installed ? "add" : "remove")} {ComponentIds.Name(component)}");
        if (installed) Missing.Remove(component); else Missing.Add(component);
        return Task.FromResult(false);
    }
    public Exception? LatestFailure { get; set; }
    // A component's own newest, where a test names one; Newest otherwise.
    public Dictionary<Component, Version> NewestOf { get; } = [];
    public Task<Release?> Latest(Component component)
    {
        if (LatestFailure is { } failure) return Task.FromException<Release?>(failure);
        var newest = NewestOf.GetValueOrDefault(component, Newest);
        return Task.FromResult<Release?>(new Release(newest, $"v{newest}", null) { Requires = RequiresOf.GetValueOrDefault(component) });
    }
    public Task<bool> Update(Action<string> log, IReadOnlyList<(Component Component, Release? Release)> components)
    {
        Calls.Add("update " + string.Join(",", components.Select(c => ComponentIds.Name(c.Component))));
        foreach (var (component, release) in components)
            if (component == FailsAt) throw new InvalidOperationException("the download broke off");
            else if (release is not null && !StaysWhereItIs.Contains(component)) Versions[component] = release.Version;
        Replacing?.Invoke();
        return Task.FromResult(false);
    }

    // An install in phases, as the real hosts run one: each phase's marker, then a line of its own.
    public IReadOnlyList<string>? Phases { get; init; }
    public IReadOnlyList<string> InstallPlan(InstallRequest request) => Phases ?? ["Installing Dockyard"];

    public IReadOnlyList<string> InstallLines { get; init; } = [];

    public Task<bool> Install(Action<string> log, InstallRequest request)
    {
        foreach (var line in InstallLines) log(line);
        foreach (var phase in Phases ?? [])
        {
            log(InstallPhases.Start(phase));
            log($"doing {phase}");
        }
        Calls.Add($"install dashboard={request.Dashboard} silent={request.Silent}");
        Replacing?.Invoke();
        Requests.Add(request);
        if (Failure is not null) throw Failure;
        Installed = true;
        if (!IgnoresDashboard) Dashboard = request.Dashboard;
        return Task.FromResult(RebootNeeded);
    }

    public Task Resume(Action<string> log)
    {
        Calls.Add("resume");
        return Task.CompletedTask;
    }

    public int TrayServicesStarted;
    public string? TrayServicesWarning { get; init; }
    public void StartTrayServices(Action<string> warn)
    {
        Interlocked.Increment(ref TrayServicesStarted);
        if (TrayServicesWarning is { } warning) warn(warning);
    }

    public void StartApp() => Calls.Add("start");
    public int DashboardStarts { get; private set; }
    public void StartDashboard() => DashboardStarts++;
    // What the host does to a running dashboard while it installs or updates, as replacing its files closes it.
    public Action? Replacing { get; set; }
    public string DoneMessage(bool reboot) => reboot ? "reboot" : "done";

    public Task<bool> SetDashboard(Action<string> log, bool installed)
    {
        Calls.Add(installed ? "add" : "remove");
        Dashboard = installed;
        return Task.FromResult(false);
    }

    public IReadOnlyList<Component> KeepableOnUninstall { get; set; } = [];

    public Task Uninstall(Action<string> log, bool removeData, bool silent, IReadOnlyCollection<Component> keep)
    {
        Calls.Add(keep.Count == 0 ? $"uninstall data={removeData}" : $"uninstall data={removeData} keep={string.Join(',', keep.Select(ComponentIds.Name))}");
        UninstalledSilently = silent;
        Installed = false;
        Dashboard = false;
        return Task.CompletedTask;
    }

    public void ReleaseResources() { }
}
