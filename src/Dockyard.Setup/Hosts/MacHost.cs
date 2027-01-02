using System.Runtime.Versioning;
using Dockyard.Core;

namespace Dockyard.Hosts;

// The Mac's side of IEngineHost. The VM, the components, the install and the trust store each have a class of their own.
[SupportedOSPlatform("macos")]
sealed class MacHost(ICommandRunner runner, Func<bool>? ping = null, Func<bool>? helperAnswers = null, string? localAssets = null) : IEngineHost
{
    readonly MacVm vm = new(runner, ping, helperAnswers);
    readonly MacComponents parts = new(runner, Downloads.NewClient(), localAssets);
    readonly MacTrust trust = new(runner);
    ToolComponents Tools => new(new Homebrew(runner), new MacDockyardSource(runner, parts), () => Settings.Load().Source, new ToolLedger(Path.Combine(Paths.SettingsDir, "package-tools.json")), TargetVersions.Of);
    MacSetup Setup => new(runner, parts, vm, Tools);

    public IReadOnlyList<EngineInfo> Engines => EngineTables.Mac;

    public IReadOnlyList<ComponentInfo> Components => Catalog;

    public static IReadOnlyList<ComponentInfo> Catalog { get; } =
    [
        new(Component.DockyardCli, ComponentTitles.Of(Component.DockyardCli), Flag: "cli", Note: "The dockyard command. It or the dashboard has to stay: either one updates and uninstalls Dockyard."),
        new(Component.LinuxEngine, "Docker Engine (Linux VM)", RequiredBecause: "it runs your containers, and it is the only engine here. Uninstall removes it.", RequiredFlag: "linux-engine"),
        new(Component.DockyardEngine, ComponentTitles.Of(Component.DockyardEngine), RequiredBecause: "it is the Linux VM's image, from the engine's own releases; the Docker Engine in it comes with it."),
        new(Component.DockerCli, "Docker CLI", RequiredBecause: "the engine, Compose and Buildx are used through it.", RequiredFlag: "docker-cli"),
        new(Component.Compose, "Docker Compose", Flag: "compose", Note: "Needs the Docker CLI. The dashboard's Compose actions use it."),
        new(Component.Buildx, "Docker Buildx", Flag: "buildx", Note: "Needs the Docker CLI. docker build uses it."),
        Core.Tools.Kind.Info,
        Core.Tools.Kubectl.Info,
        Core.Tools.Helm.Info,
        new(Component.Tray, "Dockyard menu bar app", Flag: "tray", Note: "Optional. Keeps the engine in the menu bar and starts at login."),
        new(Component.Dashboard, "Dashboard", Flag: "dashboard", Note: "Optional. Opens from the menu bar."),
    ];

    public bool IsInstalled => MacBundles.IsInstalled(File.Exists);

    public Task<bool> IsRunning(EngineId engine) => vm.IsRunning();
    public Task Start(EngineId engine) => vm.Start();
    public Task Stop(EngineId engine) => vm.Stop("asked to stop the engine");
    public Task<EngineRecovery?> Recovery(EngineId engine) => vm.Recovery();

    public EngineId ActiveEngine() => EngineId.Linux;

    public Task UseContext(EngineId engine) => runner.Check(MacLayout.Docker, "context", "use", MacLayout.Context);

    public Task<SemVer?> Installed(Component component) => Core.Tools.Find(component) is { } tool ? Tools.Installed(tool) : parts.Installed(component);
    public Task<Release?> Latest(Component component) => Core.Tools.Find(component) is { } tool ? Tools.Latest(tool) : parts.Latest(component);
    public string? NoVersionBecause(Component component) => component == Component.LinuxEngine ? "It comes with the Dockyard engine. To change it, choose the version of the Dockyard engine."
        : Core.Tools.Find(component) is null ? null
        : Core.Tools.Find(component) is { } tool && PublishedVersions.Has(tool) ? null
        : Tools.Packages is null ? VersionChoice.DockerBuilds : "Homebrew installs only its newest version.";
    public Task<bool> HasVersion(Component component, SemVer version) =>
        Core.Tools.Find(component) is { } tool ? Tools.HasVersion(tool, version, parts.Downloader) : parts.HasVersion(component, version);
    public Task<string?> Source(Component component) => Core.Tools.Find(component) is { } tool ? Tools.Source(tool) : Task.FromResult<string?>("Dockyard");

    public string CaDirectory => Path.Combine(MacLayout.DataDir, "ca");
    public ICaKeyStore CaKeys => new KeychainCaKey(MacLayout.LoginKeychain);
    public Task<bool> TrustCa(Action<string> log, string certificateFile, bool silent) => trust.TrustCa(log, certificateFile, silent);
    public Task UntrustCa(Action<string> log, string certificateFile, bool silent) => trust.UntrustCa(log, certificateFile, silent);

    public ICaKeyStore DomainCaKeys(string domain) => new KeychainCaKey(MacLayout.LoginKeychain, $"Dockyard CA key for {domain}");

    // The resolver first: declining it leaves nothing trusted. Trust then asks as the local CA's does, in the login keychain.
    public async Task<bool> DeclareDomain(Action<string> log, string domain, string certificateFile)
    {
        if ((await runner.Run("/usr/bin/osascript", MacScripts.AdminShell(MacScripts.InstallDeclaredResolver(domain)))).ExitCode != 0)
            throw new InvalidOperationException($"Administrator approval was declined, so this Mac was not told to ask Dockyard about names under {domain}");
        log($"This Mac asks Dockyard about names under {domain}");
        return await trust.TrustCa(log, certificateFile, silent: false, domain);
    }

    public async Task RemoveDomain(Action<string> log, string domain, string certificateFile, bool silent)
    {
        await trust.UntrustCa(log, certificateFile, silent, domain);
        if (!File.Exists(MacScripts.DeclaredResolver(domain))) return;
        var script = $"rm -f {MacScripts.DeclaredResolver(domain)}";
        if ((await runner.Run("sudo", "-n", "/bin/sh", "-c", script)).ExitCode != 0 && (silent || (await runner.Run("/usr/bin/osascript", MacScripts.AdminShell(script))).ExitCode != 0))
            log($"{MacScripts.DeclaredResolver(domain)} stays until it is removed with an administrator's approval; it sends names under {domain} to Dockyard");
    }

    public string? OwnSocket => MacLayout.DockerSocket;

    public Task ApplyEngineConfiguration(Action<string> log) => vm.ApplyEngineConfiguration(log);

    public Task<string?> ReadEngineSettings(EngineId engine) => Task.FromResult<string?>(RenderedEngineSettings.Read());
    public Task ApplyEngineSettings(Action<string> log, EngineId engine, string json) => RenderedEngineSettings.Apply(log, json, vm.ApplyEngineConfiguration);

    public async Task<bool> Update(Action<string> log, IReadOnlyList<(Component Component, Release? Release)> components)
    {
        var tools = Tools;
        var restart = false;
        foreach (var (component, release) in components)
        {
            if (Core.Tools.Find(component) is { } tool)
            {
                await tools.Install(log, tool);
                continue;
            }
            switch (component)
            {
                // The engine's own release, whichever app is installed: a running engine restarts only for a new image, and a
                // stopped one stays stopped with the new files in place (EngineRestartRule).
                case Component.DockyardEngine:
                    await parts.PlaceEngine(log, release?.Tag);
                    await vm.PrepareForInstall(log);
                    break;
                // The command, and dockyard-host with it where no bundle brings its own.
                case Component.DockyardCli:
                    await parts.PlaceCli(log, release?.Tag);
                    if (!MacBundles.HasBundleHelper) await parts.PlaceHost(log, release?.Tag);
                    restart = true;
                    break;
                case Component.Tray:
                    await parts.PlaceTray(log, release?.Tag);
                    StartApp();
                    break;
            }
        }
        if (MacBundles.BundleUpdate(components) is { } bundle)
        {
            await parts.UpdateBundle(log, bundle.Tag);
            restart = true;
        }
        await MacSetup.FindBrewPlugins(log, tools);
        return restart;
    }

    // The dockyard command is a file of its own in ~/.dockyard/cli, outside the tray's and the dashboard's bundles.
    public bool SelfUpdateStops(Component app) => false;

    public bool RunsFromInstallLocation => MacSetup.RunsFromInstallLocation;

    public bool HasDashboard => MacComponents.HasDashboard;
    public string? DashboardExe => Path.Combine(MacBundles.AppBase, MacLayout.DashboardName);
    public string CliExe => MacLayout.CliExe;

    // The dashboard's bundle brings dockyard-host, so the helper the host's launch agent names moves with it either way.
    public async Task<bool> SetDashboard(Action<string> log, bool installed)
    {
        if (installed) await parts.AddDashboard(log);
        else
        {
            await parts.PlaceHost(log);
            await parts.RemoveDashboard(log);
        }
        await vm.PrepareForInstall(log);
        await vm.ApplyEngineConfiguration(log);
        return false;
    }

    public async Task<bool> SetComponent(Action<string> log, Component component, bool installed, bool removeData = false)
    {
        if (component == Component.Dashboard) return await SetDashboard(log, installed);
        if (component == Component.DockyardCli)
        {
            if (installed) await parts.PlaceCli(log);
            else MacComponents.RemoveCli(log);
            await Setup.LinkCli(log, installed);
            return false;
        }
        if (component == Component.Tray)
        {
            if (installed)
            {
                await parts.PlaceTray(log);
                await MacSetup.AddLoginItem(log);
                StartApp();
            }
            else
            {
                MacSetup.RemoveLoginItem(log);
                await parts.RemoveTray(log);
            }
            return false;
        }
        if (Core.Tools.Find(component) is not { } tool) throw new InvalidOperationException($"{component} cannot be changed here");
        var tools = Tools;
        if (!installed) await tools.Remove(log, tool);
        else if (await tools.Install(log, tool)) await MacSetup.FindBrewPlugins(log, tools);
        return false;
    }

    public IReadOnlyList<string> InstallPlan(InstallRequest request) => InstallPhases.Mac(request.TrustHttps);

    public async Task<bool> Install(Action<string> log, InstallRequest request)
    {
        await Setup.Install(log, request, this);
        return false;
    }

    public void StartApp()
    {
        if (!File.Exists(MacLayout.LaunchAgent) || !MacComponents.HasTray) return;
        Shell.Spawn("/usr/bin/open", MacBundles.TrayBundle).Dispose();
    }

    public void StartDashboard()
    {
        if (MacComponents.HasDashboard) Shell.Spawn("/usr/bin/open", MacBundles.BundleLocation).Dispose();
    }

    public string DoneMessage(bool reboot) => File.Exists(MacLayout.LaunchAgent) ? "Done. Dockyard runs in the menu bar." : "Done. Dockyard and the docker command are ready.";

    public Task Uninstall(Action<string> log, bool removeData, bool silent, IReadOnlyCollection<Component> keep) => Setup.Uninstall(log, removeData, silent, this);

    public void ReleaseResources() => vm.ReleaseResources();
}
