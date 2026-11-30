using System.Runtime.Versioning;
using System.Text.Json.Nodes;
using Dockyard.Core;

namespace Dockyard.Hosts;

// Windows' side of IEngineHost. The WSL engine, the Windows engine's service, the tray's services and the elevated setup
// steps each have a class of their own.
[SupportedOSPlatform("windows")]
sealed class WindowsHost : IEngineHost
{
    public const string Linux = "linux";
    public const string Windows = "win";

    readonly ICommandRunner runner;
    readonly WslDistro distro;
    readonly WslEngine wsl;
    readonly WindowsTrayServices tray = new();
    readonly Winget winget;
    readonly ToolComponents tools;

    public WindowsHost(ICommandRunner runner)
    {
        this.runner = runner;
        distro = new WslDistro(runner);
        wsl = new WslEngine(distro);
        winget = new Winget(runner);
        tools = new ToolComponents(winget, new WindowsDockyardSource(), () => Settings.Load().Source, MachineTools.Ledger);
    }

    public IReadOnlyList<EngineInfo> Engines { get; } =
    [
        new(Linux, "Linux", "Linux containers", $"WSL distro '{WslDistro.DefaultName}'", "linux", Paths.LinuxHost, nameof(Component.LinuxEngine)),
        new(Windows, "Windows", "Windows containers", "ltsc2025 · process isolation", "win", Paths.WindowsHost, nameof(Component.Engine)),
    ];

    public IReadOnlyList<ComponentInfo> Components => Catalog;

    public static IReadOnlyList<ComponentInfo> Catalog { get; } = CatalogFor(desktop: true);

    public static bool IsClientSku(string? installationType) => installationType == "Client";

    public static IReadOnlyList<ComponentInfo> CatalogFor(bool desktop) =>
    [
        new(nameof(Component.DockyardCli), Updates.Title(Component.DockyardCli), Flag: "cli", Note: "The dockyard command. It or the dashboard has to stay: either one updates and uninstalls Dockyard."),
        new(nameof(Component.DockerCli), Updates.Title(Component.DockerCli), RequiredBecause: "both engines, Compose and Buildx are used through it.", RequiredFlag: "docker-cli"),
        new(nameof(Component.Engine), Updates.Title(Component.Engine), Flag: "windows-engine", Note: "Windows containers. Its images stay when you remove it. One engine has to stay.", IsEngine: true),
        new(nameof(Component.LinuxEngine), Updates.Title(Component.LinuxEngine), CheckNeedsEngine: Linux, Flag: "linux-engine", Note: "Linux containers. Its images stay when you remove it. One engine has to stay.", IsEngine: true),
        new(nameof(Component.Compose), Updates.Title(Component.Compose), Flag: "compose", Note: "Needs the Docker CLI. The dashboard's Compose actions use it."),
        new(nameof(Component.Buildx), Updates.Title(Component.Buildx), Flag: "buildx", Note: "Needs the Docker CLI. docker build uses it."),
        Tools.Kind.Component with { Note = "Local Kubernetes clusters in containers. Needs the Linux engine; the dashboard makes and runs its clusters with it." },
        Tools.Kubectl.Component,
        Tools.Helm.Component,
        new(nameof(Component.Tray), Updates.Title(Component.Tray), Flag: "tray", Note: "Optional. Keeps the engines in the notification area and starts at logon.", Default: desktop),
        new(nameof(Component.Dashboard), Updates.Title(Component.Dashboard), Flag: "dashboard", Note: "Optional. The only Dockyard window: containers, clusters, Setup and Settings.", Default: desktop),
    ];

    public bool IsInstalled => IsInstalledWhere(File.Exists);
    internal static bool IsInstalledWhere(Func<string, bool> exists) =>
        exists(Paths.InstalledMarker) && ThisApp.EitherInstalled(exists, Paths.DockyardCliExe, Paths.DashboardExe);
    public ICaKeyStore CaKeys => new DpapiCaKey(((IEngineHost)this).CaDirectory);
    public ICaKeyStore DomainCaKeys(string domain) => new DpapiCaKey(((IEngineHost)this).DomainCaDirectory(domain));

    public Task<bool> IsRunning(string engine) => Task.Run(() => engine == Linux ? wsl.IsRunning() : WindowsServiceEngine.IsRunning());

    public Task Start(string engine) => engine == Linux ? wsl.Start() : WindowsServiceEngine.Start();
    public Task Stop(string engine) => engine == Linux ? wsl.Stop() : WindowsServiceEngine.Stop();

    public string ActiveEngine()
    {
        try
        {
            var config = JsonNode.Parse(File.ReadAllText(Path.Combine(Paths.UserProfile, ".docker", "config.json")));
            return config?["currentContext"]?.GetValue<string>() == "win" ? Windows : Linux;
        }
        // No config, or one docker itself could not read either: docker then uses its default, which setup makes linux.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) { return Linux; }
    }

    public Task UseContext(string engine) => runner.Check(Paths.DockerCli, "context", "use", engine == Windows ? "win" : "linux");

    public Task<SemVer?> Installed(string component) =>
        Tools.Find(component) is { } tool ? tools.Installed(tool) : Updates.Installed(Enum.Parse<Component>(component));
    public Task<Release?> Latest(string component) =>
        Tools.Find(component) is { } tool ? tools.Latest(tool) : Updates.Latest(Enum.Parse<Component>(component));
    public Task<string?> Source(string component) => Tools.Find(component) is { } tool ? tools.Source(tool) : Task.FromResult<string?>("Dockyard");

    public async Task<bool> Update(Action<string> log, IReadOnlyList<(string Component, Release? Release)> components)
    {
        var parsed = components.Select(c => (Component: Enum.Parse<Component>(c.Component), c.Release)).ToList();

        var machine = parsed.Select(c => c.Component).Where(c => c == Component.Engine || Tools.Find(c.ToString()) is not null).ToList();
        if (machine.Count > 0)
        {
            await WindowsSetup.MachineUpdate(log, machine);
            await FindWingetPlugins(log);
        }

        if (parsed.FirstOrDefault(c => c.Component == Component.LinuxEngine) is { Release: { } linux })
            await wsl.Update(log, linux);

        if (parsed.FirstOrDefault(c => c.Component == Component.DockyardCli) is { Release: { } cli })
            await WindowsSetup.UpdateCli(log, cli);

        if (parsed.FirstOrDefault(c => c.Component == Component.Dashboard) is { Release: { } dashboard })
            await WindowsSetup.UpdateDashboard(log, dashboard);

        if (parsed.FirstOrDefault(c => c.Component == Component.Tray) is { Release: { } tray })
            await WindowsSetup.UpdateTray(log, tray);
        return false;
    }

    public async Task<bool> SetComponent(Action<string> log, string component, bool installed, bool removeData = false)
    {
        switch (component)
        {
            case nameof(Component.Dashboard):
                return await SetDashboard(log, installed);
            case nameof(Component.Tray):
                return await SetTray(log, installed);
            case nameof(Component.LinuxEngine):
                // First: a declined approval then leaves everything as it was.
                await WindowsSetup.MachineComponent(log, component, installed);
                if (installed)
                {
                    await UserSetup.EnableLinuxEngine(log);
                    if (tray.Started) tray.StartDomainRelay();
                    return false;
                }
                await wsl.Stop();
                await UserSetup.DisableLinuxEngine(log, removeData);
                tray.StopDomainRelay();
                return false;
            case nameof(Component.Engine) when !installed:
                await UserSetup.RemoveContext("win", "linux", log);
                break;
        }
        if (Tools.Find(component) is { } tool)
        {
            if (installed) await RemoveUserCopy(log, tool);
            await WindowsSetup.MachineComponent(log, component, installed);
            if (installed) await FindWingetPlugins(log);
            return false;
        }
        await WindowsSetup.MachineComponent(log, component, installed);
        if (component == nameof(Component.Engine) && installed) await UserSetup.AddContext("win", Paths.WindowsHost);
        return false;
    }

    public Task<bool> TrustCa(Action<string> log, string certificateFile, bool silent) => WindowsSetup.TrustCa(log, certificateFile);
    public Task UntrustCa(Action<string> log, string certificateFile, bool silent) => WindowsSetup.UntrustCa(log, certificateFile);
    public Task<bool> DeclareDomain(Action<string> log, string domain, string certificateFile) => WindowsSetup.DeclareDomain(log, domain, certificateFile);
    public Task RemoveDomain(Action<string> log, string domain, string certificateFile, bool silent) => WindowsSetup.RemoveDomain(log, domain);

    static bool LinuxEngineWanted => !Settings.Load().RemovedComponents.Contains(nameof(Component.LinuxEngine));

    public Task ApplyEngineConfiguration(Action<string> log) => wsl.ApplyEngineConfiguration(log);

    public async Task<string?> ReadEngineSettings(string engine) => engine == Linux
        ? RenderedEngineSettings.Read()
        : File.Exists(MachineEngine.DaemonJsonFile) ? await File.ReadAllTextAsync(MachineEngine.DaemonJsonFile) : "{}";

    // dockerd checks a file without starting: the Linux one in the distro, the Windows one next to the engine.
    public async Task<string?> ValidateEngineSettings(string engine, string json)
    {
        if (EngineSettings.Problem(json) is { } problem) return problem;
        if (engine == Linux)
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

    public async Task ApplyEngineSettings(Action<string> log, string engine, string json)
    {
        if (engine == Linux)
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
        else await Elevation.Run(log, "--machine-daemon-json", MachineTrust.EncodeCertificate(json));
    }

    public bool RunsFromInstallLocation => Paths.IsInstalledCopy;

    // dockyard.exe is a file of its own here, which the tray and the dashboard only start.
    public bool SelfUpdateStops(string app) => false;

    public bool HasDashboard => Paths.HasDashboard;
    public string? DashboardExe => Paths.DashboardExe;

    public async Task<bool> SetDashboard(Action<string> log, bool installed)
    {
        await WindowsSetup.SetDashboard(log, installed);
        return false;
    }

    async Task<bool> SetTray(Action<string> log, bool installed)
    {
        string? downloaded = null;
        try
        {
            string? zip = null;
            if (installed)
            {
                log("Downloading the Dockyard tray");
                downloaded = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}");
                zip = await Updates.DownloadComponentAsset(Updates.TrayComponent, Updates.TrayZipPattern, downloaded);
            }
            // First: a declined approval then leaves everything as it was.
            await WindowsSetup.MachineComponent(log, nameof(Component.Tray), installed, zip);
            UserSetup.SetTrayLogon(installed);
            if (installed) StartApp();
            return false;
        }
        finally
        {
            if (downloaded is not null && Directory.Exists(downloaded)) Directory.Delete(downloaded, recursive: true);
        }
    }

    public IReadOnlyList<string> InstallPlan(InstallRequest request) => InstallPhases.Windows(request.Without, request.TrustHttps);

    public async Task<bool> Install(Action<string> log, InstallRequest request)
    {
        foreach (var tool in Tools.All.Where(t => !request.Without.Contains(t.Id))) await RemoveUserCopy(log, tool);
        log("Administrator step");
        var reboot = await WindowsSetup.MachineInstall(log, request.Dashboard, request.Without);
        log("User step");
        var withLinux = !request.Without.Contains(nameof(Component.LinuxEngine));
        var hadDistro = withLinux && await distro.Exists();
        try
        {
            if (withLinux) log(InstallPhases.Start(InstallPhases.LinuxEngine));
            await UserSetup.Install(log, request.Image, request.Without);
        }
        catch (Exception ex) when (reboot)
        {
            // WSL does not work until the restart its install asked for, and the rest of setup needs WSL.
            log($"The Linux engine has to wait for the restart ({ex.Message})");
            var app = UserSetup.ResumeApp(ThisApp.Current, MachineSetup.InstallsCli(request.Without), request.Dashboard);
            UserSetup.ResumeAfterReboot(app, request.Dashboard, log);
            return true;
        }
        await FindWingetPlugins(log);
        if (hadDistro) await UpdateLinuxEngineIfNewer(log);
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
        await UserSetup.Install(log, without: Settings.Load().RemovedComponents);
    }

    public void StartApp()
    {
        if (File.Exists(Paths.AppExe)) Shell.StartUnelevated(Paths.AppExe);
    }

    public string DoneMessage(bool reboot) => reboot
        ? "Restart Windows to finish. Dockyard carries on by itself after the restart."
        : File.Exists(Paths.AppExe) ? "Done. Dockyard runs in the tray." : "Done. Dockyard and the docker command are ready.";

    public IReadOnlyList<string> KeepableOnUninstall { get; } =
        [nameof(Component.Engine), nameof(Component.LinuxEngine), nameof(Component.DockerCli), nameof(Component.Compose), nameof(Component.Buildx), .. Tools.Standalone.Select(t => t.Id)];

    public async Task Uninstall(Action<string> log, bool removeData, bool silent, IReadOnlyCollection<string> keep)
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
            if (await Latest(nameof(Component.LinuxEngine)) is { } latest && await Installed(nameof(Component.LinuxEngine)) is { } installed && latest.Version > installed)
                await wsl.Update(log, latest);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            log($"The Linux engine was left as it is ({ex.Message}); dockyard update, or Update in the dashboard's Settings › Updates & components, tries again");
        }
    }

    public void StartTrayServices() => tray.Start(LinuxEngineWanted, wsl.RelayToEngine);

    public void ReleaseResources() => wsl.ReleaseResources();
}
