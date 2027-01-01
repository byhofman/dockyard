using System.Runtime.Versioning;
using Dockyard.Core;

namespace Dockyard.Hosts;

// What Dockyard installs on a Linux host: its three apps (the command, the tray and the dashboard), each as a package or,
// where there is no apt or dnf, as a tarball, and the Docker packages it keeps up to date and their plugins.
[SupportedOSPlatform("linux")]
sealed class LinuxComponents(ICommandRunner runner, LinuxRoot root, HttpClient http, string? localAssets = null)
{
    ComponentReleases? releases;
    ComponentReleases Releases => releases ??= ComponentReleases.For(Installed, localAssets, http, TargetVersions.Of);
    public PinnedDownloads Downloader { get; } = new(http);

    static readonly string[] Packages = ["docker-ce", "docker-ce-cli", "containerd.io", "docker-buildx-plugin", "docker-compose-plugin"];

    public static bool RunsFromInstallLocation =>
        new[] { LinuxLayout.CliDir, LinuxLayout.DashboardDir, LinuxLayout.TrayDir }.Contains(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparer.Ordinal);

    public static bool HasDashboard => File.Exists(LinuxLayout.Dashboard);
    public static bool HasCli => File.Exists(LinuxLayout.CliExe);
    public static bool HasTray => File.Exists(LinuxLayout.InstalledExe);

    public async Task<SemVer?> Installed(Component component) => component switch
    {
        Component.SystemDocker => SemVer.FindPlain((await runner.Run("dockerd", "--version")).Output),
        Component.Compose => SemVer.FindPlain((await runner.Run("docker", "compose", "version", "--short")).Output),
        Component.Buildx => SemVer.FindPlain((await runner.Run("docker", "buildx", "version")).Output),
        Component.DockyardCli => HasCli ? await AppVersion(App.Cli) : null,
        Component.Tray => HasTray ? await AppVersion(App.Tray) : null,
        Component.Dashboard => HasDashboard ? SemVer.Find((await runner.Run(LinuxLayout.Dashboard, "--version")).Output) : null,
        Component.DockyardEngine => await LinuxAgent.Version(),
        _ => null,
    };

    enum App { Cli, Dashboard, Tray }

    static string Dir(App app) => app switch { App.Cli => LinuxLayout.CliDir, App.Dashboard => LinuxLayout.DashboardDir, _ => LinuxLayout.TrayDir };
    static string HomeDir(App app) => app switch { App.Cli => LinuxLayout.HomeDir, App.Dashboard => LinuxLayout.DashboardHomeDir, _ => LinuxLayout.TrayHomeDir };
    static bool IsPackaged(App app) => Dir(app) == app switch { App.Cli => LinuxLayout.PackageDir, App.Dashboard => LinuxLayout.DashboardPackageDir, _ => LinuxLayout.TrayPackageDir };
    static string PackageName(App app) => app switch { App.Cli => "dockyard", App.Dashboard => "dockyard-dashboard", _ => "dockyard-tray" };
    static string ReleaseOf(App app) => app switch { App.Cli => ComponentIndex.CliComponent, App.Dashboard => ComponentIndex.DashboardComponent, _ => ComponentIndex.TrayComponent };
    static string PackagePattern(App app, string? packageManager) => app switch
    {
        App.Cli => LinuxLayout.AppPackage(packageManager),
        App.Dashboard => LinuxLayout.DashboardPackage(packageManager),
        _ => LinuxLayout.TrayPackage(packageManager),
    };
    static string TarballPattern(App app) => app switch { App.Cli => LinuxLayout.Tarball, App.Dashboard => LinuxLayout.DashboardTarball, _ => LinuxLayout.TrayTarball };

    public static bool IsPackagedApp(Component component) => IsPackaged(component switch
    {
        Component.Dashboard => App.Dashboard,
        Component.Tray => App.Tray,
        _ => App.Cli,
    });

    // Setup runs from a download and can be newer than what is installed.
    async Task<SemVer?> AppVersion(App app)
    {
        if (!IsPackaged(app))
        {
            var file = LinuxLayout.VersionFileIn(Dir(app));
            return File.Exists(file) ? SemVer.Find(await File.ReadAllTextAsync(file)) : null;
        }
        var dpkg = await root.TryRun("dpkg-query", "-W", "-f", "${Version}", PackageName(app));
        var version = dpkg is { ExitCode: 0 } ? dpkg.Output : (await root.TryRun("rpm", "-q", "--qf", "%{VERSION}", PackageName(app)))?.Output;
        // Packages write a prerelease as 0.13.0~beta.1, so that it sorts before 0.13.0 as semver does.
        return SemVer.Find(version?.Replace('~', '-'));
    }

    static (string Component, string Pattern)? Asset(Component component) => component switch
    {
        Component.DockyardCli => (ComponentIndex.CliComponent, LinuxLayout.AppPackage("apt")),
        Component.Dashboard => (ComponentIndex.DashboardComponent, LinuxLayout.DashboardPackage("apt")),
        Component.Tray => (ComponentIndex.TrayComponent, LinuxLayout.TrayPackage("apt")),
        Component.DockyardEngine => (ComponentIndex.EngineComponent, ComponentIndex.GuestAsset),
        _ => null,
    };

    public async Task<Release?> Latest(Component component) => component switch
    {
        Component.SystemDocker => DockerReleases.LinuxDocker,
        Component.Compose => DockerReleases.LinuxCompose,
        Component.Buildx => DockerReleases.LinuxBuildx,
        _ => Asset(component) is var (name, pattern) ? await Releases.LatestComponentAsset(name, pattern) : null,
    };

    // Whether the publisher has it: a package repository is only known once the tool's own is set up.
    public Task<bool> IsPublished(CliTool tool, SemVer version) =>
        tool.Id is Component.Kubectl or Component.Helm && Tools.Pinned(tool) is { DownloadUrl: { } url } pin
            ? Releases.Exists(url.Replace($"v{pin.Version}", $"v{version}") + (tool.Id == Component.Kubectl ? ".sha256" : ".sha256sum"))
            : Task.FromResult(true);

    public async Task<bool> HasVersion(Component component, SemVer version) => Asset(component) is var (name, pattern) && await Releases.HasRelease(name, version, pattern);

    // The engine release's guest bundle, checked against its SHA256SUMS: the agent comes out of it. Without a tag, the
    // installed engine's release, or the latest for a new install; a bundle given with --assets wins.
    public Task<string> DownloadEngine(string dir, string? tag = null) =>
        Releases.DownloadComponentAsset(ComponentIndex.EngineComponent, ComponentIndex.GuestAsset, dir, tag);

    public async Task UpdateDockerPackages(Action<string> log)
    {
        var os = OsRelease.Parse(await File.ReadAllTextAsync("/etc/os-release"));
        string[] command = os.PackageManager switch
        {
            "apt" => ["apt-get", "install", "-y", "--only-upgrade", .. Packages],
            "dnf" => ["dnf", "-y", "upgrade", .. Packages],
            _ => throw new InvalidOperationException("Update Docker with your distribution's package manager"),
        };
        log($"Updating Docker packages with {command[0]}");
        var r = await root.RunElevated(["env", "DEBIAN_FRONTEND=noninteractive", .. command]);
        foreach (var line in LinuxRoot.Lines(r.Output + r.Error).TakeLast(6)) log("  " + line);
        if (r.ExitCode != 0) throw new InvalidOperationException($"{command[0]} failed ({r.ExitCode})");
    }

    static string PluginPackage(string? packageManager, Component component) => (packageManager, component) switch
    {
        ("apt" or "dnf", Component.Compose) => "docker-compose-plugin",
        ("apt" or "dnf", Component.Buildx) => "docker-buildx-plugin",
        (_, Component.Compose) => "docker-compose",
        _ => "docker-buildx",
    };

    public async Task ChangePlugin(Action<string> log, Component component, bool installed)
    {
        var os = OsRelease.Parse(await File.ReadAllTextAsync("/etc/os-release"));
        var family = os.Family;
        var package = PluginPackage(family, component);
        if (installed)
        {
            await root.RunSetup(log, "add-plugin", package);
            return;
        }
        string[] command = family switch
        {
            "apt" => ["env", "DEBIAN_FRONTEND=noninteractive", "apt-get", "remove", "-y", "-qq", package],
            "dnf" => ["dnf", "-y", "-q", "remove", package],
            "pacman" => ["pacman", "-R", "--noconfirm", package],
            "zypper" => ["zypper", "--non-interactive", "remove", package],
            _ => throw new InvalidOperationException($"Remove {package} with your distribution's package manager"),
        };
        var r = await root.RunElevated(command);
        foreach (var line in LinuxRoot.Lines(r.Output + r.Error).TakeLast(4)) log("  " + line);
        if (r.ExitCode != 0) throw new InvalidOperationException($"Removing {package} failed ({r.ExitCode}): {LinuxRoot.Lines(r.Error).LastOrDefault()}");
        log($"Removed {package}");
    }

    public Task StopDashboard() => runner.StopMatching(LinuxLayout.DashboardProcesses);
    public Task StopTray() => runner.StopMatching(LinuxLayout.TrayProcesses);

    public Task UpdateCli(Action<string> log, string? tag) => Place(log, App.Cli, tag);
    public Task UpdateDashboard(Action<string> log, string? tag) => Place(log, App.Dashboard, tag);
    public Task UpdateTray(Action<string> log, string? tag) => Place(log, App.Tray, tag);

    public async Task SetCli(Action<string> log, bool installed)
    {
        if (installed) await Place(log, App.Cli, tag: null);
        else await Remove(log, App.Cli);
    }

    public async Task SetDashboard(Action<string> log, bool installed)
    {
        await StopDashboard();
        if (installed) await Place(log, App.Dashboard, tag: null);
        else await Remove(log, App.Dashboard);
    }

    public async Task SetTray(Action<string> log, bool installed)
    {
        await StopTray();
        if (installed) await Place(log, App.Tray, tag: null);
        else if (HasTray) await Remove(log, App.Tray);
    }

    // Puts the apps chosen in place and takes the others away; one running from where it is installed stays as it is.
    public async Task InstallApps(Action<string> log, bool cli, bool dashboard, bool tray)
    {
        var change = LinuxLayout.AppsToChange(ThisApp.Current, RunsFromInstallLocation, new(cli, HasCli), new(dashboard, HasDashboard), new(tray, HasTray));
        if (change.PlaceTray || change.RemoveTray) await StopTray();
        if (change.PlaceCli) await Place(log, App.Cli, tag: null);
        if (change.PlaceDashboard) await Place(log, App.Dashboard, tag: null);
        if (change.PlaceTray) await Place(log, App.Tray, tag: null);
        if (change.RemoveTray) await Remove(log, App.Tray);
        if (change.RemoveDashboard) await Remove(log, App.Dashboard);
        if (change.RemoveCli) await Remove(log, App.Cli);
    }

    async Task Place(Action<string> log, App app, string? tag)
    {
        var os = OsRelease.Parse(await File.ReadAllTextAsync("/etc/os-release"));
        if (os.HasPackages) await InstallPackage(log, os.PackageManager, app, tag);
        else await InstallFromTarball(log, app, tag);
    }

    async Task Remove(Action<string> log, App app)
    {
        if (IsPackaged(app))
        {
            var os = OsRelease.Parse(await File.ReadAllTextAsync("/etc/os-release"));
            string[] command = os.PackageManager == "dnf"
                ? ["dnf", "-y", "-q", "remove", PackageName(app)]
                : ["env", "DEBIAN_FRONTEND=noninteractive", "apt-get", "remove", "-y", "-qq", PackageName(app)];
            var r = await root.RunElevated(command);
            foreach (var line in LinuxRoot.Lines(r.Output + r.Error).TakeLast(4)) log("  " + line);
            if (r.ExitCode != 0) throw new InvalidOperationException($"Removing {PackageName(app)} failed ({r.ExitCode}): {LinuxRoot.Lines(r.Error).LastOrDefault()}");
        }
        else
        {
            var dir = HomeDir(app);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            if (app == App.Cli && new FileInfo(LinuxLayout.HomeLink).LinkTarget is not null) File.Delete(LinuxLayout.HomeLink);
        }
        log(app switch { App.Cli => "Removed the dockyard command", App.Dashboard => "Removed the dashboard", _ => "Removed the tray" });
    }

    // Without the package's own release number: dockyard-0.16.0-1 is 0.16.0 and no prerelease of it.
    internal static bool IsOlder(string package, SemVer? installed) =>
        installed is not null && SemVer.FindPlain(Path.GetFileName(package)) is { } wanted && wanted < installed;

    async Task InstallPackage(Action<string> log, string? packageManager, App app, string? tag)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}");
        try
        {
            log($"Downloading {PackageName(app)}");
            var package = await Releases.DownloadComponentAsset(ReleaseOf(app), PackagePattern(app, packageManager), dir, tag);
            // apt hands local packages to its unprivileged _apt user.
            File.SetUnixFileMode(dir, (UnixFileMode)0b111_101_101);
            File.SetUnixFileMode(package, (UnixFileMode)0b110_100_100);
            // dnf takes an older package only as a downgrade.
            var older = packageManager == "dnf" && IsOlder(package, await AppVersion(app));
            string[] command = packageManager == "dnf"
                ? ["dnf", "-y", "-q", older ? "downgrade" : "install", package]
                : ["env", "DEBIAN_FRONTEND=noninteractive", "apt-get", "install", "-y", "-qq", "--allow-downgrades", package];
            log($"Installing {Path.GetFileName(package)}");
            var r = await root.RunElevated(command);
            foreach (var line in LinuxRoot.Lines(r.Output + r.Error).TakeLast(4)) log("  " + line);
            if (r.ExitCode != 0) throw new InvalidOperationException($"{command[0]} failed ({r.ExitCode}): {LinuxRoot.Lines(r.Error).LastOrDefault()}");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    // Neither apt nor dnf: the app's tarball in the user's home, no root needed for the app itself.
    async Task InstallFromTarball(Action<string> log, App app, string? tag)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}");
        var home = HomeDir(app);
        try
        {
            log($"Downloading {PackageName(app)}");
            var tarball = await Releases.DownloadComponentAsset(ReleaseOf(app), TarballPattern(app), dir, tag);
            var extracted = Path.Combine(dir, "extracted");
            Directory.CreateDirectory(extracted);
            await runner.Check("tar", "-xzf", tarball, "-C", extracted);
            var folder = Directory.GetDirectories(extracted).Single();
            Directory.CreateDirectory(home);
            foreach (var stale in LinuxLayout.FilesNotIn(Directory.GetFiles(home), Directory.GetFiles(folder))) File.Delete(stale);
            foreach (var file in Directory.GetFiles(folder)) File.Move(file, Path.Combine(home, Path.GetFileName(file)), overwrite: true);
            await File.WriteAllTextAsync(LinuxLayout.VersionFileIn(home), SemVer.Find(Path.GetFileName(tarball))?.ToString() ?? "");
            if (app == App.Cli)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LinuxLayout.HomeLink)!);
                File.Delete(LinuxLayout.HomeLink);
                File.CreateSymbolicLink(LinuxLayout.HomeLink, Path.Combine(home, LinuxLayout.Cli));
            }
            log($"Installed {home}");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
