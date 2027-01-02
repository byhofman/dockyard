using System.Runtime.Versioning;
using Dockyard.Core;
using Dockyard.Engine;

namespace Dockyard.Hosts;

// A Linux host's side of IEngineHost: the system's dockerd, started on demand. Getting root, the components, the install
// and the trust store each have a class of their own.
[SupportedOSPlatform("linux")]
sealed class LinuxHost : IEngineHost
{

    readonly ICommandRunner runner;
    readonly LinuxComponents components;
    readonly LinuxSetup setup;
    readonly LinuxTrust trust;
    readonly LinuxAgent agent;
    readonly ToolComponents tools;

    public LinuxHost(ICommandRunner runner, string? localAssets = null)
    {
        this.runner = runner;
        var root = new LinuxRoot(runner);
        components = new LinuxComponents(runner, root, Downloads.NewClient(), localAssets);
        tools = new ToolComponents(new LinuxPackages(root), new LinuxDockyardSource(runner, root, components.Downloader), () => Settings.Load().Source, new ToolLedger(Path.Combine(Paths.SettingsDir, "package-tools.json")), TargetVersions.Of);
        setup = new LinuxSetup(root, components, tools);
        trust = new LinuxTrust(root);
        agent = new LinuxAgent(root);
    }

    // Docker's own pieces are the Engine package's business here; the other tools are each their own.
    static CliTool? Tool(Component component) => Core.Tools.Standalone.FirstOrDefault(t => t.Id == component);

    public IReadOnlyList<EngineInfo> Engines => EngineTables.Linux;

    public IReadOnlyList<ComponentInfo> Components => Catalog;

    public static IReadOnlyList<ComponentInfo> Catalog { get; } = CatalogFor(desktop: LinuxLayout.HasDisplay(Environment.GetEnvironmentVariable("DISPLAY"), Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")));

    // The tray and the dashboard need a display: without one a new install leaves them out unless asked.
    public static IReadOnlyList<ComponentInfo> CatalogFor(bool desktop) =>
    [
        new(Component.DockyardCli, ComponentTitles.Of(Component.DockyardCli), Flag: "cli", Note: "The dockyard command. It or the dashboard has to stay: either one updates and uninstalls Dockyard."),
        new(Component.SystemDocker, "Docker Engine & CLI", RequiredBecause: "it is what Dockyard starts and stops. It stays yours to remove with your package manager, also after uninstalling Dockyard.", RequiredFlag: "linux-engine"),
        new(Component.DockyardEngine, ComponentTitles.Of(Component.DockyardEngine), RequiredBecause: "it is Dockyard's agent next to Docker, from the engine's own releases: container names, host.docker.internal and the load balancers."),
        new(Component.Compose, "Docker Compose", Flag: "compose", Note: "Needs Docker. The dashboard's Compose actions use it."),
        new(Component.Buildx, "Docker Buildx", Flag: "buildx", Note: "Needs Docker. docker build uses it."),
        Core.Tools.Kind.Info,
        Core.Tools.Kubectl.Info,
        Core.Tools.Helm.Info,
        new(Component.Tray, "Dockyard tray", Flag: "tray", Note: "Optional. Keeps the engine in the system tray and starts at login.", Default: desktop),
        new(Component.Dashboard, "Dashboard", Flag: "dashboard", Note: "Optional. A package of its own, so the dockyard command can go without it.", Default: desktop),
    ];

    public bool IsInstalled => LinuxLayout.IsInstalled(File.Exists);

    public async Task<bool> IsRunning(EngineId engine) =>
        (await runner.Run("systemctl", "is-active", "--quiet", "docker.service")).ExitCode == 0;

    public async Task Start(EngineId engine)
    {
        await runner.Check("systemctl", "start", "docker.socket", "docker.service");
        await Wait.For(() => File.Exists(EngineEndpoints.EngineSocket), TimeSpan.FromSeconds(30), "Docker engine");
    }

    // The socket is stopped too: otherwise any client (the dashboard reconnecting) would start the engine again right away.
    public Task Stop(EngineId engine) => runner.Check("systemctl", "stop", "docker.socket", "docker.service", "containerd.service");

    public EngineId ActiveEngine() => EngineId.Linux;

    public Task UseContext(EngineId engine) => runner.Check("docker", "context", "use", "default");

    const string DaemonJson = "/etc/docker/daemon.json";

    public async Task<string?> ReadEngineSettings(EngineId engine) => File.Exists(DaemonJson) ? await File.ReadAllTextAsync(DaemonJson) : "{}";

    public async Task<string?> ValidateEngineSettings(EngineId engine, string json)
    {
        if (EngineSettings.Problem(json) is { } problem) return problem;
        var temp = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(temp, json);
            var r = await runner.Run("dockerd", "--validate", "--config-file", temp);
            return r.ExitCode == 0 ? null : (r.Error + r.Output).Trim() is { Length: > 0 } text ? text : $"dockerd refused it ({r.ExitCode})";
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
        finally { File.Delete(temp); }
    }

    // The agent's DNS stays in a file that names it; the rest is the system's Docker's, as the user wrote it.
    public async Task ApplyEngineSettings(Action<string> log, EngineId engine, string json)
    {
        if (EngineSettings.Problem(json) is { } problem) throw new InvalidOperationException(problem);
        var existing = File.Exists(DaemonJson) ? await File.ReadAllTextAsync(DaemonJson) : null;
        var content = EngineConfig.NamesTheAgent(existing) ? EngineConfig.WithDockyard(json, HostProxySettings.FromEnvironment(Environment.GetEnvironmentVariable)) : json;
        var dir = Directory.CreateTempSubdirectory("dockyard-daemon-json").FullName;
        try
        {
            var file = Path.Combine(dir, "daemon.json");
            await File.WriteAllTextAsync(file, content);
            File.SetUnixFileMode(dir, (UnixFileMode)0b111_101_101);
            await new LinuxRoot(runner).RunSetup(log, "daemon-json", "", file);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // Docker's own pieces come from the distribution's package manager, Dockyard too where there is apt or dnf.
    public async Task<string?> Source(Component component)
    {
        if (Tool(component) is { } tool) return await tools.Source(tool);
        var family = OsRelease.ThisMachine()?.Family;
        return component is Component.SystemDocker or Component.Compose or Component.Buildx ? family
            : LinuxComponents.IsPackagedApp(component) ? family : "Dockyard";
    }

    public Task<SemVer?> Installed(Component component) => Tool(component) is { } tool ? tools.Installed(tool) : components.Installed(component);
    public Task<Release?> Latest(Component component) => Tool(component) is { } tool ? tools.Latest(tool) : components.Latest(component);

    public string? NoVersionBecause(Component component) => component is Component.SystemDocker or Component.Compose or Component.Buildx
            ? "It comes from your distribution's packages, so its version is chosen with your package manager."
        : Tool(component) is not { } tool ? null
        : tools.Packages is { } packages && LinuxPackages.CanChoose(tool) ? null
        : VersionChoice.OwnDownload(tools.Packages is null && LinuxPackages.CanChoose(tool) ? "the package manager" : null);
    public Task<bool> HasVersion(Component component, SemVer version) => Tool(component) is { } tool ? components.IsPublished(tool, version) : components.HasVersion(component, version);

    public async Task<bool> SetComponent(Action<string> log, Component component, bool installed, bool removeData = false)
    {
        if (component == Component.Dashboard) return await SetDashboard(log, installed);
        if (component == Component.DockyardCli)
        {
            await components.SetCli(log, installed);
            return false;
        }
        if (component == Component.Tray)
        {
            await setup.SetTray(log, installed);
            if (installed) StartApp();
            return false;
        }
        if (Tool(component) is { } tool)
        {
            if (installed) await tools.Install(log, tool);
            else await tools.Remove(log, tool);
            return false;
        }
        if (component is not (Component.Compose or Component.Buildx)) throw new InvalidOperationException($"{ComponentIds.Name(component)} cannot be changed here");
        await components.ChangePlugin(log, component, installed);
        return false;
    }

    public async Task<bool> Update(Action<string> log, IReadOnlyList<(Component Component, Release? Release)> components)
    {
        if (components.Any(c => c.Component is Component.SystemDocker or Component.Compose or Component.Buildx)) await this.components.UpdateDockerPackages(log);
        foreach (var (component, _) in components)
            if (Tool(component) is { } tool) await tools.Install(log, tool);
        if (components.FirstOrDefault(c => c.Component == Component.DockyardEngine) is { Release: { } engine }) await UpdateEngine(log, engine.Tag);
        var apps = AppUpdates(components);
        if (apps.Count == 0) return false;
        foreach (var (component, tag) in apps)
            switch (component)
            {
                case Component.Dashboard:
                    await this.components.StopDashboard();
                    await this.components.UpdateDashboard(log, tag);
                    break;
                case Component.Tray:
                    await this.components.StopTray();
                    await this.components.UpdateTray(log, tag);
                    StartApp();
                    break;
                default:
                    await this.components.UpdateCli(log, tag);
                    break;
            }
        return apps.Any(a => a.Component == ((IEngineHost)this).SelfComponent);
    }

    // The engine's own release, whichever app is installed.
    async Task UpdateEngine(Action<string> log, string tag)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}");
        try
        {
            var bundle = await components.DownloadEngine(dir, tag);
            await agent.Update(log, bundle, EngineRelease.OfAsset(bundle));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    // Each app is a package or tarball of its own, from its own release.
    internal static IReadOnlyList<(Component Component, string Tag)> AppUpdates(IReadOnlyList<(Component Component, Release? Release)> components) =>
        [.. components.Where(c => c.Component is Component.DockyardCli or Component.Dashboard or Component.Tray && c.Release is not null).Select(c => (c.Component, c.Release!.Tag))];

    public bool RunsFromInstallLocation => LinuxComponents.RunsFromInstallLocation;

    public bool HasDashboard => LinuxComponents.HasDashboard;
    public string? DashboardExe => LinuxLayout.Dashboard;
    public string CliExe => LinuxLayout.CliExe;

    public async Task<bool> SetDashboard(Action<string> log, bool installed)
    {
        await components.SetDashboard(log, installed);
        return false;
    }

    public IReadOnlyList<string> InstallPlan(InstallRequest request) => InstallPhases.Linux(request.Without, request.TrustHttps);

    public async Task<bool> Install(Action<string> log, InstallRequest request)
    {
        await setup.Install(log, request, this);
        return false;
    }

    public void StartApp()
    {
        if (!File.Exists(LinuxSetup.AutostartFile) || !LinuxComponents.HasTray) return;
        if (!LinuxLayout.HasDisplay(Environment.GetEnvironmentVariable("DISPLAY"), Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))) return;
        Shell.Spawn(LinuxLayout.InstalledExe).Dispose();
    }

    public void StartDashboard()
    {
        if (!File.Exists(LinuxLayout.Dashboard)) return;
        if (!LinuxLayout.HasDisplay(Environment.GetEnvironmentVariable("DISPLAY"), Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))) return;
        Shell.Spawn(LinuxLayout.Dashboard).Dispose();
    }

    public string DoneMessage(bool reboot) => "Done. Dockyard and the docker command are ready.";

    // Docker's packages, the engine and the docker command among them, stay on Linux anyway.
    public IReadOnlyList<Component> KeepableOnUninstall { get; } = [.. Tools.Standalone.Select(t => t.Id)];

    public Task Uninstall(Action<string> log, bool removeData, bool silent, IReadOnlyCollection<Component> keep) => setup.Uninstall(log, removeData, silent, this, keep);

    public void ReleaseResources() { }

    public Task<bool> TrustCa(Action<string> log, string certificateFile, bool silent) => trust.TrustCa(log, certificateFile);
    public Task UntrustCa(Action<string> log, string certificateFile, bool silent) => trust.UntrustCa(log, certificateFile);
    public Task<bool> DeclareDomain(Action<string> log, string domain, string certificateFile) => trust.DeclareDomain(log, domain, certificateFile);
    public Task RemoveDomain(Action<string> log, string domain, string certificateFile, bool silent) => trust.RemoveDomain(log, domain);
}
