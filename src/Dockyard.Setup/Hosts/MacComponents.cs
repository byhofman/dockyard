using System.Diagnostics;
using System.Runtime.Versioning;
using Dockyard.Core;

namespace Dockyard.Hosts;

// What Dockyard puts in place on a Mac apart from the tools: the three apps (the CLI in ~/.dockyard/cli, Dockyard.app with
// the dashboard and dockyard-host, Dockyard Tray.app with the tray), dockyard-host for a CLI without the dashboard, the VM
// files from the engine's release, and the docker CLI and its plugins where no Homebrew brings them.
[SupportedOSPlatform("macos")]
sealed class MacComponents(ICommandRunner runner, HttpClient http, string? localAssets = null, ComponentReleases? releases = null)
{
    ComponentReleases? releases = releases;
    ComponentReleases Releases => releases ??= ComponentReleases.For(Installed, localAssets, http, TargetVersions.Of);
    public PinnedDownloads Downloader { get; } = new(http);

    public static bool HasDashboard => MacBundles.HasDashboardIn(MacBundles.AppBase);
    public static bool HasTray => File.Exists(MacBundles.InstalledExe);

    public async Task<SemVer?> Installed(Component component) => component switch
    {
        Component.LinuxEngine => File.Exists(MacLayout.RootRelease) ? MacReleases.DockerVersion(await File.ReadAllTextAsync(MacLayout.RootRelease)) : null,
        // The release the VM boots: prepare writes root-release from the VM files it copied the root image from.
        Component.DockyardEngine => File.Exists(MacLayout.RootRelease) ? EngineRelease.Version(await File.ReadAllTextAsync(MacLayout.RootRelease)) : null,
        Component.DockyardCli => File.Exists(MacLayout.CliExe) ? SemVer.Find((await runner.Run(MacLayout.CliExe, "--version")).Output) : null,
        Component.Tray => HasTray ? InstalledBundleVersion(MacBundles.TrayBase) : null,
        Component.Dashboard => await InstalledDashboardVersion(),
        _ => null,
    };

    async Task<SemVer?> InstalledDashboardVersion() =>
        HasDashboard ? SemVer.Find((await runner.Run(Path.Combine(MacBundles.AppBase, MacLayout.DashboardName), "--version")).Output) : null;

    // Setup runs from a download and can be newer than what is installed.
    static SemVer? InstalledBundleVersion(string macosDir)
    {
        var plist = Path.Combine(macosDir, "..", "Info.plist");
        return File.Exists(plist) ? MacBundles.BundleVersion(File.ReadAllText(plist)) : null;
    }

    public static bool HasBundle => MacBundles.Bundle(MacBundles.AppBase + Path.DirectorySeparatorChar) is { } bundle && Directory.Exists(bundle);

    static (string Component, string Pattern)? Asset(Component component) => component switch
    {
        Component.DockyardEngine => (ComponentIndex.EngineComponent, ComponentIndex.VmAsset),
        Component.DockyardCli => (ComponentIndex.CliComponent, MacReleases.CliAsset),
        Component.Dashboard => (ComponentIndex.DashboardComponent, MacReleases.BundleZip),
        Component.Tray => (ComponentIndex.TrayComponent, MacReleases.TrayZip),
        _ => null,
    };

    // Docker in the VM comes with the engine's release, so the Linux engine has no update of its own: its newest is what
    // it has.
    public async Task<Release?> Latest(Component component) => component switch
    {
        Component.LinuxEngine => await Installed(Component.LinuxEngine) is { } docker ? new Release(docker, "", null) : null,
        _ => Asset(component) is var (name, pattern) ? await Releases.LatestComponentAsset(name, pattern) : null,
    };

    public async Task<bool> HasVersion(Component component, SemVer version) => Asset(component) is var (name, pattern) && await Releases.HasRelease(name, version, pattern);

    // Puts Dockyard.app where it belongs: the bundle this process runs from (a disk image or a translocated copy), or the
    // dashboard's release. vm.json points at its engine parts, so it has to stay there. Nothing under ~/.dockyard is
    // touched. Only that bundle's dashboard stops: its VM keeps running, and a Dockyard somewhere else is none of this
    // setup's business.
    public Task PlaceBundle(Action<string> log, string? fromBundle, string? tag = null) =>
        Place(log, MacBundles.BundleLocation, ComponentIndex.DashboardComponent, MacReleases.BundleZip, MacLayout.BundleName, fromBundle, tag,
            MacBundles.BundleAppsPattern);

    // Dockyard Tray.app from the tray's release; the login item points at it.
    public Task PlaceTray(Action<string> log, string? tag = null) =>
        Place(log, MacBundles.TrayBundle, ComponentIndex.TrayComponent, MacReleases.TrayZip, MacLayout.TrayBundleName, fromBundle: null, tag,
            target => MacBundles.ProcessPattern(target + "/Contents/MacOS/" + MacLayout.TrayExeName));

    async Task Place(Action<string> log, string target, string component, string zipPattern, string bundleName, string? fromBundle, string? tag, Func<string, string> runningPattern)
    {
        if (fromBundle == target) return;
        string? downloaded = null;
        try
        {
            var source = fromBundle;
            if (source is null)
            {
                log($"Downloading {bundleName}");
                downloaded = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}");
                var zip = await Releases.DownloadComponentAsset(component, zipPattern, downloaded, tag);
                await runner.Check("/usr/bin/ditto", "-x", "-k", zip, downloaded);
                source = Path.Combine(downloaded, bundleName);
            }
            var incoming = target + ".new";
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (Directory.Exists(incoming)) Directory.Delete(incoming, recursive: true);
            await runner.Check("/usr/bin/ditto", source, incoming);
            await runner.Run("/usr/bin/xattr", "-dr", "com.apple.quarantine", incoming);
            await runner.Run("/usr/bin/pkill", "-f", runningPattern(target));
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            Directory.Move(incoming, target);
            log($"Installed {target}");
        }
        finally
        {
            if (downloaded is not null && Directory.Exists(downloaded)) Directory.Delete(downloaded, recursive: true);
        }
    }

    // The dashboard is the bundle, with the dockyard-host that the CLI then no longer needs of its own.
    public async Task AddDashboard(Action<string> log, string? tag = null)
    {
        await PlaceBundle(log, fromBundle: null, tag);
        RemoveOwnHost(log);
    }

    // The whole bundle goes; the caller puts dockyard-host in ~/.dockyard first.
    public async Task RemoveDashboard(Action<string> log)
    {
        if (MacBundles.Bundle(MacBundles.AppBase + Path.DirectorySeparatorChar) is not { } bundle || !Directory.Exists(bundle)) return;
        await runner.StopMatching(MacBundles.BundleAppsPattern(bundle));
        Directory.Delete(bundle, recursive: true);
        log($"Removed the dashboard ({bundle})");
    }

    public async Task RemoveTray(Action<string> log)
    {
        var bundle = MacBundles.TrayBundle;
        await runner.StopMatching(MacBundles.ProcessPattern(bundle + "/Contents/MacOS/" + MacLayout.TrayExeName));
        if (!Directory.Exists(bundle)) return;
        Directory.Delete(bundle, recursive: true);
        log($"Removed the tray ({bundle})");
    }

    // Downloads the dashboard's release zip (no quarantine attribute, so Gatekeeper does not block it) and swaps the
    // app bundle once this process has exited.
    public async Task UpdateBundle(Action<string> log, string? tag)
    {
        var bundle = MacBundles.Bundle(MacBundles.AppBase + Path.DirectorySeparatorChar) is { } b && Directory.Exists(b) ? b
            : throw new InvalidOperationException("Dockyard.app is not installed; run dockyard setup again");
        var dir = Path.Combine(Path.GetTempPath(), $"dockyard-update-{Guid.NewGuid():N}");
        var zip = await Releases.DownloadComponentAsset(ComponentIndex.DashboardComponent, MacReleases.BundleZip, dir, tag);
        await runner.Check("/usr/bin/ditto", "-x", "-k", zip, dir);
        var script = Path.Combine(dir, "swap.sh");
        await File.WriteAllTextAsync(script, MacScripts.SwapScript(Environment.ProcessId, Path.Combine(dir, "Dockyard.app"), bundle));
        Process.Start(new ProcessStartInfo("/bin/sh", [script]) { UseShellExecute = false })?.Dispose();
        log($"Replacing {bundle} and restarting");
    }

    // The CLI that runs puts itself in place; anything else takes the CLI's release, or the file --assets names. Renamed into
    // place: a new inode, so a running copy goes on undisturbed.
    public async Task PlaceCli(Action<string> log, string? tag = null)
    {
        var self = ThisApp.Current == RunningApp.Cli && tag is null ? Paths.Self : null;
        if (self == MacLayout.CliExe) return;
        var dir = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}");
        try
        {
            var file = self ?? await Releases.DownloadComponentAsset(ComponentIndex.CliComponent, MacReleases.CliAsset, dir, tag);
            Directory.CreateDirectory(MacLayout.CliDir);
            PlaceExecutable(file, MacLayout.CliExe);
            log($"Installed {MacLayout.CliExe}");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    public static void RemoveCli(Action<string> log)
    {
        if (!Directory.Exists(MacLayout.CliDir)) return;
        Directory.Delete(MacLayout.CliDir, recursive: true);
        log($"Removed {MacLayout.CliExe}");
    }

    // dockyard-host comes from the CLI's release, already signed with the virtualization entitlement, which works outside a
    // bundle too.
    public async Task PlaceHost(Action<string> log, string? cliTag = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}");
        try
        {
            log("Downloading dockyard-host for the dockyard command");
            var host = await Releases.DownloadComponentAsset(ComponentIndex.CliComponent, MacReleases.HostAsset, dir, cliTag);
            Directory.CreateDirectory(MacLayout.OwnHostDir);
            PlaceExecutable(host, MacLayout.OwnHelper);
            log($"Installed {MacLayout.OwnHelper}");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    // A bundle brings its own; the engine runs on it from its next start.
    public static void RemoveOwnHost(Action<string> log)
    {
        if (!MacBundles.HasBundleHelper || !Directory.Exists(MacLayout.OwnHostDir)) return;
        Directory.Delete(MacLayout.OwnHostDir, recursive: true);
        log("The engine runs on Dockyard.app's dockyard-host from its next start");
    }

    // The VM files when there are none yet: the installed engine's release, or the latest for a new install.
    public async Task EnsureEngine(Action<string> log)
    {
        if (!File.Exists(Path.Combine(MacLayout.VmAssets, EngineRelease.File))) await PlaceEngine(log);
    }

    // The VM files of an engine release, checked against its SHA256SUMS, in place of the ones there. The engine reads them
    // only when it boots; MacVm.PrepareForInstall then decides whether it restarts for them (EngineRestartRule.ForImage).
    public async Task PlaceEngine(Action<string> log, string? tag = null, string? target = null)
    {
        target ??= MacLayout.VmAssets;
        var dir = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}");
        var incoming = target + ".new";
        try
        {
            log("Downloading the engine's VM files");
            var tarball = await Releases.DownloadComponentAsset(ComponentIndex.EngineComponent, ComponentIndex.VmAsset, dir, tag);
            if (Directory.Exists(incoming)) Directory.Delete(incoming, recursive: true);
            Directory.CreateDirectory(incoming);
            await runner.Check("/usr/bin/tar", "-xzf", tarball, "-C", incoming);
            if (!File.Exists(Path.Combine(incoming, EngineRelease.File)))
                throw new InvalidOperationException($"{Path.GetFileName(tarball)} holds no {EngineRelease.File}, so it is no engine's VM files");
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            Directory.Move(incoming, target);
            log($"Installed the VM files of engine {EngineRelease.Version(await File.ReadAllTextAsync(Path.Combine(target, EngineRelease.File)))} in {target}");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            if (Directory.Exists(incoming)) Directory.Delete(incoming, recursive: true);
        }
    }

    static void PlaceExecutable(string file, string target)
    {
        var incoming = target + ".new";
        File.Copy(file, incoming, overwrite: true);
        File.SetUnixFileMode(incoming, (UnixFileMode)0b111_101_101);
        File.Move(incoming, target, overwrite: true);
    }

    public async Task InstallCli(Action<string> log, Release release)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var tgz = Path.Combine(dir, "docker.tgz");
            await Downloader.Download(release, tgz);
            await runner.Check("/usr/bin/tar", "-xzf", tgz, "-C", dir, "docker/docker");
            Directory.CreateDirectory(MacLayout.BinDir);
            File.Copy(Path.Combine(dir, "docker", "docker"), MacLayout.DockerCli, overwrite: true);
            File.SetUnixFileMode(MacLayout.DockerCli, (UnixFileMode)0b111_101_101);
            log($"docker CLI {release.Version} in {MacLayout.BinDir}");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    public async Task InstallPlugin(Action<string> log, CliTool tool, Release pin, SemVer? version)
    {
        Directory.CreateDirectory(MacLayout.PluginDir);
        var target = Path.Combine(MacLayout.PluginDir, tool.Command);
        MacPlugins.SetAsideLinkedPlugin(target, MacLayout.PluginLinksDir);
        var release = await Downloader.Tool(tool, pin, version, target);
        log($"{tool.Command} {release.Tag}");
    }

    public static void RemovePlugin(string name) => MacPlugins.RemovePlugin(Path.Combine(MacLayout.PluginDir, name), MacLayout.PluginLinksDir);
}
