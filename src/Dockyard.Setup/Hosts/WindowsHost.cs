using System.Runtime.Versioning;
using Dockyard.Core;
using Dockyard.Engine;

namespace Dockyard.Hosts;

// Windows' side of IEngineHost. The WSL engine, the Windows engine's service, the tray's services and the elevated setup
// steps each have a class of their own.
[SupportedOSPlatform("windows")]
sealed class WindowsHost : IEngineHost
{

    readonly ICommandRunner runner;
    readonly WslDistro distro;
    readonly WslEngine wsl;
    readonly WindowsTrayServices tray = new();
    readonly Winget winget;
    readonly ToolComponents tools;
    readonly ComponentReleases releases;
    readonly PinnedDownloads pinned;

    public WindowsHost(ICommandRunner runner, string? localAssets = null)
    {
        this.runner = runner;
        var http = Downloads.NewClient();
        releases = ComponentReleases.For(WindowsVersions.Installed, localAssets, http, TargetVersions.Of);
        pinned = new PinnedDownloads(http);
        distro = new WslDistro(runner);
        wsl = new WslEngine(distro, pinned);
        winget = new Winget(runner);
        tools = new ToolComponents(winget, new WindowsDockyardSource(releases, pinned), () => Settings.Load().Source, MachineTools.Ledger, TargetVersions.Of);
    }

    public IReadOnlyList<EngineInfo> Engines => EngineTables.Windows;

    public IReadOnlyList<ComponentInfo> Components => Catalog;

    public static IReadOnlyList<ComponentInfo> Catalog { get; } = CatalogFor(desktop: true);

    public static IReadOnlyList<ComponentInfo> CatalogFor(bool desktop) =>
    [
        new(Component.DockyardCli, ComponentTitles.Of(Component.DockyardCli), Flag: "cli", Note: "The dockyard command. It or the dashboard has to stay: either one updates and uninstalls Dockyard."),
        new(Component.DockerCli, ComponentTitles.Of(Component.DockerCli), RequiredBecause: "both engines, Compose and Buildx are used through it.", RequiredFlag: "docker-cli"),
        new(Component.Engine, ComponentTitles.Of(Component.Engine), Flag: "windows-engine", Note: "Windows containers. Its images stay when you remove it. One engine has to stay.", IsEngine: true),
        new(Component.LinuxEngine, ComponentTitles.Of(Component.LinuxEngine), CheckNeedsEngine: EngineId.Linux, Flag: "linux-engine", Note: "Linux containers. Its images stay when you remove it. One engine has to stay.", IsEngine: true),
        new(Component.DockyardEngine, ComponentTitles.Of(Component.DockyardEngine), CheckNeedsEngine: EngineId.Linux, RequiredBecause: "it is Dockyard's part of the Linux engine (its start script and agent), from the engine's own releases; it goes with the Linux engine."),
        new(Component.Compose, ComponentTitles.Of(Component.Compose), Flag: "compose", Note: "Needs the Docker CLI. The dashboard's Compose actions use it."),
        new(Component.Buildx, ComponentTitles.Of(Component.Buildx), Flag: "buildx", Note: "Needs the Docker CLI. docker build uses it."),
        Tools.Kind.Info with { Note = "Local Kubernetes clusters in containers. Needs the Linux engine; the dashboard makes and runs its clusters with it." },
        Tools.Kubectl.Info,
        Tools.Helm.Info,
        new(Component.Tray, ComponentTitles.Of(Component.Tray), Flag: "tray", Note: "Optional. Keeps the engines in the notification area and starts at logon.", Default: desktop),
        new(Component.Dashboard, ComponentTitles.Of(Component.Dashboard), Flag: "dashboard", Note: "Optional. The only Dockyard window: containers, clusters, Setup and Settings.", Default: desktop),
    ];

    public bool IsInstalled => IsInstalledWhere(File.Exists);
    internal static bool IsInstalledWhere(Func<string, bool> exists) =>
        exists(Paths.InstalledMarker) && ThisApp.EitherInstalled(exists, Paths.DockyardCliExe, Paths.DashboardExe);
    public ICaKeyStore CaKeys => new DpapiCaKey(((IEngineHost)this).CaDirectory);
    public ICaKeyStore DomainCaKeys(string domain) => new DpapiCaKey(((IEngineHost)this).DomainCaDirectory(domain));

    public Task<bool> IsRunning(EngineId engine) => Task.Run(() => engine == EngineId.Linux ? wsl.IsRunning() : WindowsServiceEngine.IsRunning());

    public Task<EngineRecovery?> Recovery(EngineId engine) => engine == EngineId.Linux ? wsl.Recovery() : Task.FromResult<EngineRecovery?>(null);

    public Task Start(EngineId engine) => engine == EngineId.Linux ? wsl.Start() : WindowsServiceEngine.Start();
    public Task Stop(EngineId engine) => engine == EngineId.Linux ? wsl.Stop() : WindowsServiceEngine.Stop();

    public EngineId ActiveEngine() => ActiveEngineIn(DockerContext.ConfigDir(Environment.GetEnvironmentVariable));

    internal static EngineId ActiveEngineIn(string configDir)
    {
        try
        {
            return EngineIds.ForContext(DockerContext.CurrentContextName(configDir) ?? "") ?? EngineId.Linux;
        }
        // No config, or one docker itself could not read either: docker then uses its default, which setup makes linux.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) { return EngineId.Linux; }
    }

    public Task UseContext(EngineId engine) => runner.Check(Paths.DockerCli, "context", "use", EngineTables.Windows.First(e => e.Engine == engine).Context);

    public Task<SemVer?> Installed(Component component) =>
        Tools.Find(component) is { } tool ? tools.Installed(tool) : WindowsVersions.Installed(component);
    public Task<Release?> Latest(Component component) =>
        Tools.Find(component) is { } tool ? tools.Latest(tool) : WindowsVersions.Latest(releases, component);
    public string? NoVersionBecause(Component component) => component is Component.Engine or Component.LinuxEngine ? VersionChoice.DockerBuilds
        : Tools.Find(component) is not null && tools.Packages is null ? VersionChoice.OwnDownload("winget") : null;
    public Task<bool> HasVersion(Component component, SemVer version) => Tools.Find(component) is not { } tool ? WindowsVersions.Has(releases, component, version) : tools.Packages?.HasVersion(tool, version) ?? Task.FromResult(true);
    public Task<string?> Source(Component component) => Tools.Find(component) is { } tool ? tools.Source(tool) : Task.FromResult<string?>("Dockyard");

    public async Task<bool> Update(Action<string> log, IReadOnlyList<(Component Component, Release? Release)> components)
    {
        var machine = components.Select(c => c.Component).Where(c => c == Component.Engine || Tools.Find(c) is not null).ToList();
        if (machine.Count > 0)
        {
            await WindowsSetup.MachineUpdate(releases, log, machine);
            await FindWingetPlugins(log);
        }

        if (components.FirstOrDefault(c => c.Component == Component.LinuxEngine) is { Release: { } linux })
            await wsl.Update(log, linux);

        if (components.FirstOrDefault(c => c.Component == Component.DockyardEngine) is { Release: { } engine })
            await UpdateEngine(log, engine.Tag);

        if (components.FirstOrDefault(c => c.Component == Component.DockyardCli) is { Release: { } cli })
            await WindowsSetup.UpdateCli(releases, pinned, log, cli);

        if (components.FirstOrDefault(c => c.Component == Component.Dashboard) is { Release: { } dashboard })
            await WindowsSetup.UpdateDashboard(releases, log, dashboard);

        if (components.FirstOrDefault(c => c.Component == Component.Tray) is { Release: { } tray })
            await WindowsSetup.UpdateTray(releases, pinned, log, tray);
        return false;
    }

    // The engine's own release, whichever app is installed: its guest bundle, checked against its SHA256SUMS, with #402's
    // restart.
    async Task UpdateEngine(Action<string> log, string? tag)
    {
        if (!LinuxEngineWanted || !await distro.Exists()) return;
        var dir = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}");
        try
        {
            var bundle = await releases.DownloadComponentAsset(ComponentIndex.EngineComponent, ComponentIndex.GuestAsset, dir, tag);
            await wsl.Apply(await UserSetup.UpdateEngine(distro, bundle, log));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    // A distro that was there before, or kept when the Linux engine was removed, gets the newest engine release setup finds.
    async Task UpdateEngineIfNewer(Action<string> log)
    {
        try
        {
            if (await Latest(Component.DockyardEngine) is { } latest && (await Installed(Component.DockyardEngine) is not { } installed || latest.Version > installed))
                await UpdateEngine(log, latest.Tag);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            log($"Dockyard's part of the Linux engine was left as it is ({ex.Message}); dockyard update, or Update in the dashboard's Settings › Updates & components, tries again");
        }
    }

    public async Task<bool> SetComponent(Action<string> log, Component component, bool installed, bool removeData = false)
    {
        switch (component)
        {
            case Component.Dashboard:
                return await SetDashboard(log, installed);
            case Component.Tray:
                return await SetTray(log, installed);
            case Component.LinuxEngine:
                // First: a declined approval then leaves everything as it was.
                await WindowsSetup.MachineComponent(releases, pinned, log, component, installed);
                if (installed)
                {
                    var kept = await distro.Exists();
                    await UserSetup.EnableLinuxEngine(releases, log);
                    if (kept) await UpdateEngineIfNewer(log);
                    if (tray.Started) await WindowsTrayServices.StartDomainRelay();
                    return false;
                }
                await wsl.Stop();
                await UserSetup.DisableLinuxEngine(log, removeData);
                await WindowsTrayServices.StopDomainRelay();
                return false;
            case Component.Engine when !installed:
                await UserSetup.RemoveContext(Paths.WindowsContext, Paths.LinuxContext, log);
                break;
        }
        if (Tools.Find(component) is { } tool)
        {
            if (installed) await RemoveUserCopy(log, tool);
            await WindowsSetup.MachineComponent(releases, pinned, log, component, installed);
            if (installed) await FindWingetPlugins(log);
            return false;
        }
        await WindowsSetup.MachineComponent(releases, pinned, log, component, installed);
        if (component == Component.Engine && installed) await UserSetup.AddContext(Paths.WindowsContext, Paths.WindowsHost);
        return false;
    }

    public Task<bool> TrustCa(Action<string> log, string certificateFile, bool silent) => WindowsSetup.TrustCa(log, certificateFile);
    public Task UntrustCa(Action<string> log, string certificateFile, bool silent) => WindowsSetup.UntrustCa(log, certificateFile);
    public Task<bool> DeclareDomain(Action<string> log, string domain, string certificateFile) => WindowsSetup.DeclareDomain(log, domain, certificateFile);
    public Task RemoveDomain(Action<string> log, string domain, string certificateFile, bool silent) => WindowsSetup.RemoveDomain(log, domain);

    static bool LinuxEngineWanted => !Settings.Load().RemovedComponents.Contains(ComponentIds.Name(Component.LinuxEngine));

    public Task ApplyEngineConfiguration(Action<string> log) => wsl.ApplyEngineConfiguration(log);

    public async Task<string?> ReadEngineSettings(EngineId engine) => engine == EngineId.Linux
        ? RenderedEngineSettings.Read()
        : File.Exists(MachineEngine.DaemonJsonFile) ? await File.ReadAllTextAsync(MachineEngine.DaemonJsonFile) : "{}";

    // dockerd checks a file without starting: the Linux one in the distro, the Windows one next to the engine.
    public async Task<string?> ValidateEngineSettings(EngineId engine, string json)
    {
        if (EngineSettings.Problem(json) is { } problem) return problem;
        if (engine == EngineId.Linux)
        {
            const string file = "/tmp/dockyard-validate.json";
            await distro.WriteFile(file, EngineConfig.WithDockyard(json));
            return Answer(await runner.Run("wsl.exe", "-d", distro.Name, "-u", "root", "--", "dockerd", "--validate", "--config-file", file));
        }
        if (!File.Exists(Paths.DockerdExe)) return null;
        var temp = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(temp, DaemonJson.WithAccessFor(json, Paths.WindowsHost, null));
            return Answer(await runner.Run(Paths.DockerdExe, "--validate", "--config-file", temp));
        }
        finally { File.Delete(temp); }
    }

    static string? Answer(ShellResult r) => r.ExitCode == 0 ? null : (r.Error + r.Output).Trim() is { Length: > 0 } text ? text : $"dockerd refused it ({r.ExitCode})";

    public async Task ApplyEngineSettings(Action<string> log, EngineId engine, string json)
    {
        if (engine == EngineId.Linux)
        {
            await RenderedEngineSettings.Apply(log, json, wsl.ApplyEngineConfiguration);
            return;
        }
        if (EngineSettings.Problem(json) is { } problem) throw new InvalidOperationException(problem);
        if (Elevation.IsElevated)
        {
            var (sid, name) = Elevation.CurrentUser;
            await MachineEngine.ApplyDaemonJson(log, json, sid, name);
        }
        else await Elevation.Run(log, null, "--machine-daemon-json", MachineTrust.EncodeCertificate(json));
    }

    public bool RunsFromInstallLocation => Paths.IsInstalledCopy;

    // dockyard.exe is a file of its own here, which the tray and the dashboard only start.
    public bool SelfUpdateStops(Component app) => false;

    public bool HasDashboard => Paths.HasDashboard;
    public string? DashboardExe => Paths.DashboardExe;
    public string CliExe => Paths.DockyardCliExe;

    public async Task<bool> SetDashboard(Action<string> log, bool installed)
    {
        await WindowsSetup.SetDashboard(releases, log, installed);
        return false;
    }

    async Task<bool> SetTray(Action<string> log, bool installed)
    {
        // First: a declined approval then leaves everything as it was.
        await WindowsSetup.MachineComponent(releases, pinned, log, Component.Tray, installed);
        UserSetup.SetTrayLogon(installed);
        if (installed) StartApp();
        return false;
    }

    public IReadOnlyList<string> InstallPlan(InstallRequest request) => InstallPhases.Windows(request.Without, request.TrustHttps);

    public async Task<bool> Install(Action<string> log, InstallRequest request)
    {
        foreach (var tool in Tools.All.Where(t => !request.Without.Contains(t.Id))) await RemoveUserCopy(log, tool);
        log("Administrator step");
        var reboot = await WindowsSetup.MachineInstall(releases, pinned, log, request.Dashboard, request.Without);
        log("User step");
        var withLinux = !request.Without.Contains(Component.LinuxEngine);
        var hadDistro = withLinux && await distro.Exists();
        try
        {
            if (withLinux) log(InstallPhases.Start(InstallPhases.LinuxEngine));
            await UserSetup.Install(releases, log, request.Image, request.Without);
        }
        catch (Exception ex) when (reboot)
        {
            // WSL does not work until the restart its install asked for, and the rest of setup needs WSL.
            log($"The Linux engine has to wait for the restart ({ex.Message})");
            var app = UserSetup.ResumeApp(ThisApp.Current, MachineSetup.InstallsCli(request.Without), request.Dashboard);
            UserSetup.ResumeAfterReboot(app, request.Dashboard, releases.LocalAssets, log);
            return true;
        }
        await FindWingetPlugins(log);
        if (hadDistro)
        {
            await UpdateEngineIfNewer(log);
            await UpdateLinuxEngineIfNewer(log);
        }
        if (request.TrustHttps)
        {
            log(InstallPhases.Start(InstallPhases.TrustedHttps));
            await Https.EnableInSetup(this, Settings.Load(), log, request.Silent);
        }
        return reboot;
    }

    // A copy winget installed for the user would keep winget from installing the machine's, and only a process without
    // administrator rights may remove it.
    async Task RemoveUserCopy(Action<string> log, CliTool tool)
    {
        if (tools.Packages is null || Winget.UserCommand(tool) is null || !await winget.IsAvailable()) return;
        await winget.RemoveUserCopy(log, tool);
    }

    static async Task FindWingetPlugins(Action<string> log)
    {
        // Each in its own package folder where winget could not link them.
        foreach (var plugin in new[] { Tools.Compose, Tools.Buildx })
            if (Winget.Command(plugin) is { } command) await DockerPlugins.AddExtraDir(log, Path.GetDirectoryName(command)!);
    }

    public async Task Resume(Action<string> log)
    {
        log("Finishing the setup after the restart");
        await UserSetup.Install(releases, log, without: [.. ComponentIds.FindAll(Catalog, Settings.Load().RemovedComponents)]);
    }

    public void StartApp()
    {
        if (File.Exists(Paths.AppExe)) Shell.StartUnelevated(Paths.AppExe);
    }

    public void StartDashboard()
    {
        if (File.Exists(Paths.DashboardExe)) Shell.StartUnelevated(Paths.DashboardExe);
    }

    public string DoneMessage(bool reboot) => reboot
        ? "Restart Windows to finish. Dockyard carries on by itself after the restart."
        : File.Exists(Paths.AppExe) ? "Done. Dockyard runs in the tray." : "Done. Dockyard and the docker command are ready.";

    public IReadOnlyList<Component> KeepableOnUninstall { get; } =
        [Component.Engine, Component.LinuxEngine, Component.DockerCli, Component.Compose, Component.Buildx, .. Tools.Standalone.Select(t => t.Id)];

    public async Task Uninstall(Action<string> log, bool removeData, bool silent, IReadOnlyCollection<Component> keep)
    {
        ReleaseResources();
        // Before the user's folder with the certificate goes; the machine step also removes it by name, to leave none behind.
        await LocalCa.Remove(((IEngineHost)this).CaDirectory, CaKeys);
        if (Directory.Exists(((IEngineHost)this).DomainCaRoot)) Directory.Delete(((IEngineHost)this).DomainCaRoot, recursive: true);
        await UserSetup.Uninstall(log, removeData, keep);
        await WindowsSetup.MachineUninstall(log, keep);
    }

    async Task UpdateLinuxEngineIfNewer(Action<string> log)
    {
        try
        {
            if (await Latest(Component.LinuxEngine) is { } latest && await Installed(Component.LinuxEngine) is { } installed && latest.Version > installed)
                await wsl.Update(log, latest);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            log($"The Linux engine was left as it is ({ex.Message}); dockyard update, or Update in the dashboard's Settings › Updates & components, tries again");
        }
    }

    public void StartTrayServices(Action<string> warn) => tray.Start(LinuxEngineWanted, wsl.RelayToEngine, warn);

    public void ReleaseResources() => wsl.ReleaseResources();
}
