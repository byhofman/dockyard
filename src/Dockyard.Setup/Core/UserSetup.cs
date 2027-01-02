using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Dockyard.Core;

// Runs as the signed-in user: the WSL distro, docker contexts and autostart are per user.
[SupportedOSPlatform("windows")]
static partial class UserSetup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string HostRunValue = "Dockyard Host";
    const string RunOnceKey = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    // Windows 11 22H2; older builds ignore the setting and warn at every WSL start.
    const int MirroredNetworkingBuild = 22621;

    public static async Task Install(ComponentReleases releases, Action<string> log, string? image = null, IReadOnlyCollection<Component>? without = null)
    {
        var withLinux = without?.Contains(Component.LinuxEngine) != true;
        if (withLinux)
        {
            await SetupDistro(releases, log, image);
            await ApplyGuest(new WslDistro(ProcessRunner.Instance), log);
        }
        await CreateContexts(log, without);
        SetMirroredNetworking(log);
        if (File.Exists(Paths.CredentialHelper)) await CredentialStore.Adopt(log, "wincred", Paths.CredentialHelper, Paths.CredentialStoreMarker);

        PinTestcontainers(log, TestcontainersFile, withLinux);

        var tray = without?.Contains(Component.Tray) != true;
        using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            foreach (var (name, command) in LogonEntries(tray, host: File.Exists(Paths.HostExe))) key.SetValue(name, command);
            if (!tray) key.DeleteValue(Paths.AppName, throwOnMissingValue: false);
        }
        if (tray) log($"{Paths.AppName} autostarts at logon");
        await StartMenu.Place(log);
    }

    static string TestcontainersFile => Path.Combine(Paths.UserProfile, ".testcontainers.properties");
    static string TestcontainersPin => $"docker.host={Paths.LinuxHost}";

    // Without the Linux engine a pin of Dockyard's own goes, and one the user wrote stays.
    internal static void PinTestcontainers(Action<string> log, string file, bool withLinux)
    {
        if (withLinux)
        {
            File.WriteAllText(file, TestcontainersPin + "\n");
            log("Testcontainers pinned to the Linux engine");
        }
        else if (File.Exists(file) && File.ReadAllText(file).Trim() == TestcontainersPin) File.Delete(file);
    }

    // The tray's entry exists only with the tray; the host keeps the Linux engine running whether it is there or not.
    public static IReadOnlyList<(string Name, string Command)> LogonEntries(bool tray, bool host)
    {
        List<(string, string)> entries = [];
        if (tray) entries.Add((Paths.AppName, $"\"{Paths.AppExe}\""));
        if (host) entries.Add((HostRunValue, $"\"{Paths.HostExe}\""));
        return entries;
    }

    public static void SetTrayLogon(bool installed)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (installed) key.SetValue(Paths.AppName, $"\"{Paths.AppExe}\"");
        else key.DeleteValue(Paths.AppName, throwOnMissingValue: false);
    }

    // What Dockyard writes into the distro at every setup. Its files from the engine's release come with the image, and with
    // an engine update after that (UpdateEngine).
    public static async Task ApplyGuest(WslDistro distro, Action<string> log)
    {
        await distro.WriteFile(WslEngineGate.TokenPath, WslEngineGate.Token(Paths.EngineTokenFile), secret: true);
        await distro.LinkDrives();
        await WriteEngineConfig(distro, log);
    }

    // The engine release's guest bundle, laid over the distro; returns what the running engine needs for it (#402).
    public static async Task<GuestRestart> UpdateEngine(WslDistro distro, string bundle, Action<string> log)
    {
        await using var stream = File.OpenRead(bundle);
        return await distro.ApplyGuest(stream, EngineRelease.OfAsset(bundle), log);
    }

    static ProxySettings? HostProxy()
    {
        if (HostProxySettings.FromEnvironment(Environment.GetEnvironmentVariable) is { } fromEnvironment) return fromEnvironment;
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
        return HostProxySettings.FromWindows(key?.GetValue("ProxyEnable") as int? ?? 0, key?.GetValue("ProxyServer") as string, key?.GetValue("ProxyOverride") as string);
    }

    // Before every start, because what Windows uses changes with the network it is on.
    public static async Task WriteEngineConfig(WslDistro distro, Action<string> log)
    {
        var proxy = await ReachableProxy(distro, HostProxy(), log);
        await distro.WriteFile("/etc/docker/daemon.json", EngineConfig.WithDockyard(EngineSettings.Load(EngineId.Linux), proxy));
        await EngineConfig.ApplyClientProxy(Paths.LinuxHost, proxy);
        if (proxy is { IsEmpty: false }) log("The Linux engine and its containers use this PC's proxy");
    }

    static async Task<ProxySettings?> ReachableProxy(WslDistro distro, ProxySettings? proxy, Action<string> log)
    {
        if (proxy is null) return null;
        List<int> unreachable = [];
        foreach (var port in HostProxySettings.LoopbackPorts(proxy))
            if (!await distro.ReachesHostPort(port)) unreachable.Add(port);
        if (unreachable.Count == 0) return proxy;
        log($"This PC's proxy listens on its own loopback (port {string.Join(", ", unreachable)}), out of reach of the Linux engine with WSL's NAT networking, so the engine connects directly. Mirrored networking or a proxy that listens on more than loopback changes that.");
        return HostProxySettings.WithoutPorts(proxy, unreachable);
    }

    // The app that ran setup finishes it after the restart, and opens the dashboard at Updates & components when that was chosen.
    public static void ResumeAfterReboot(RunningApp app, bool openDashboard, string? localAssets, Action<string> log)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunOnceKey);
        key.SetValue(Paths.AppName, ResumeCommand(app, openDashboard, localAssets));
        log("Setup carries on by itself after the restart");
    }

    // The installed copy runs then, so an app that setup left out hands it to the one that stays.
    internal static RunningApp ResumeApp(RunningApp running, bool cli, bool dashboard) =>
        running == RunningApp.Dashboard && dashboard || !cli ? RunningApp.Dashboard : RunningApp.Cli;

    public static string ResumeCommand(RunningApp app, bool openDashboard, string? assets) =>
        (app == RunningApp.Dashboard ? $"\"{Paths.DashboardExe}\" --setup --silent --resume" : $"\"{Paths.DockyardCliExe}\" setup --resume")
        + (openDashboard ? " --open-dashboard" : "") + (assets is null ? "" : $" --assets {Shell.Quote(assets)}");

    static void SetMirroredNetworking(Action<string> log)
    {
        if (Environment.OSVersion.Version.Build < MirroredNetworkingBuild) return;
        // Seen on Windows Server 2025: in mirrored mode WSL comes up with no network interfaces, and 127.0.0.1:2375 no longer
        // reaches the engine from Windows.
        if (!OsInfo.IsClientSku(OsInfo.InstallationType())) return;
        var existing = File.Exists(Paths.WslConfigFile) ? File.ReadAllText(Paths.WslConfigFile) : null;
        if (WslConfig.WithMirroredNetworking(existing) is not { } updated) return;
        File.WriteAllText(Paths.WslConfigFile, updated);
        log("WSL uses mirrored networking from its next start (~/.wslconfig)");
    }

    // keep: components that stay working. A kept Linux engine keeps dockyard-host at logon, its context and its distro with
    // the images; a kept Windows engine its context; a kept docker command the credential store it uses.
    public static async Task Uninstall(Action<string> log, bool removeData = false, IReadOnlyCollection<Component>? keep = null)
    {
        keep ??= [];
        // The tray and the dashboard hold locks in the settings folder; the one running this uninstall stays.
        MachineApps.StopApps(Environment.ProcessId);
        var keepsLinux = keep.Contains(Component.LinuxEngine);
        var keepsWindows = keep.Contains(Component.Engine);
        using (var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true))
        {
            key?.DeleteValue(Paths.AppName, throwOnMissingValue: false);
            if (!keepsLinux) key?.DeleteValue(HostRunValue, throwOnMissingValue: false);
        }
        StartMenu.Remove(log);
        if (!keepsLinux)
            foreach (var host in System.Diagnostics.Process.GetProcessesByName(Paths.HostProcess))
                using (host) try { host.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }

        if (!keep.Contains(Component.DockerCli)) await CredentialStore.Forget(Paths.CredentialStoreMarker, Paths.CredentialHelper, log);
        if (!keepsLinux) await EngineConfig.ApplyClientProxy(Paths.LinuxHost, null);
        if (File.Exists(Paths.DockerCli))
        {
            string[] gone = [.. keepsLinux ? Array.Empty<string>() : [Paths.LinuxContext], .. keepsWindows ? Array.Empty<string>() : [Paths.WindowsContext]];
            var current = (await Shell.Run(Paths.DockerCli, "context", "show")).Output.Trim();
            if (gone.Contains(current)) await Shell.Run(Paths.DockerCli, "context", "use", keepsLinux ? Paths.LinuxContext : keepsWindows ? Paths.WindowsContext : "default");
            if (gone.Length > 0)
            {
                await Shell.Run(Paths.DockerCli, ["context", "rm", "-f", .. gone]);
                log($"Removed the docker context{(gone.Length > 1 ? "s" : "")} {string.Join(" and ", gone)}");
            }
        }
        if (!keepsLinux) PinTestcontainers(log, TestcontainersFile, withLinux: false);

        if (!keepsLinux && File.Exists(Paths.WslConfigFile) && WslConfig.WithoutDockyardLine(File.ReadAllText(Paths.WslConfigFile)) is { } restored)
            File.WriteAllText(Paths.WslConfigFile, restored);

        var distro = new WslDistro(ProcessRunner.Instance);
        if (keepsLinux) log($"The '{distro.Name}' WSL distro keeps running your Linux engine, started by {Path.GetFileName(Paths.HostExe)} at logon");
        else if (await distro.Exists())
        {
            await distro.StopEngine();
            if (removeData)
            {
                await distro.Unregister();
                log($"Removed the '{distro.Name}' WSL distro with its Linux images and containers");
            }
            else log($"The '{distro.Name}' WSL distro with your Linux images and containers was kept");
        }
        RemoveSettings(log);
    }

    // A file the app running this still holds, such as its lock, stays behind rather than stopping the uninstall halfway.
    static void RemoveSettings(Action<string> log)
    {
        if (!Directory.Exists(Paths.SettingsDir)) return;
        try { Directory.Delete(Paths.SettingsDir, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            foreach (var file in Directory.EnumerateFiles(Paths.SettingsDir, "*", SearchOption.AllDirectories))
                try { File.Delete(file); } catch (Exception f) when (f is IOException or UnauthorizedAccessException) { }
            log($"{Paths.SettingsDir} is still in use and goes when you delete it");
        }
    }

    // --image, then a dockyard-linux-*.tar.gz given with --assets; without either the release asset is downloaded.
    static string? FindLocalImage(ComponentReleases releases, string? explicitPath)
    {
        if (explicitPath is not null) return File.Exists(explicitPath) ? explicitPath : throw new FileNotFoundException("Image not found", explicitPath);
        return releases.LocalAsset(ComponentIndex.ImageAsset);
    }

    static async Task SetupDistro(ComponentReleases releases, Action<string> log, string? image)
    {
        var distro = new WslDistro(ProcessRunner.Instance);
        if (await distro.Exists())
        {
            log($"WSL distro '{distro.Name}' already exists (Docker {await distro.DockerVersion()})");
            return;
        }

        var tarball = FindLocalImage(releases, image);
        string? downloaded = null;
        if (tarball is null)
        {
            log("Downloading the Linux engine image");
            tarball = downloaded = await releases.DownloadImage(Path.Combine(Path.GetTempPath(), $"dockyard-{Guid.NewGuid():N}"));
        }
        try
        {
            log($"Importing WSL distro '{distro.Name}' into {WslDistro.InstallDir}");
            await distro.Import(tarball);
            log($"Linux engine: Docker {await distro.DockerVersion()}");
        }
        finally
        {
            if (downloaded is not null) Directory.Delete(Path.GetDirectoryName(downloaded)!, recursive: true);
        }
    }

    static async Task CreateContexts(Action<string> log, IReadOnlyCollection<Component>? without = null)
    {
        var withLinux = without?.Contains(Component.LinuxEngine) != true;
        var withWindows = without?.Contains(Component.Engine) != true;
        if (withLinux) await AddContext(Paths.LinuxContext, Paths.LinuxHost);
        else await RemoveContext(Paths.LinuxContext, Paths.WindowsContext, log);
        if (withWindows) await AddContext(Paths.WindowsContext, Paths.WindowsHost);
        else await RemoveContext(Paths.WindowsContext, Paths.LinuxContext, log);
        var current = (await Shell.Check(Paths.DockerCli, "context", "show")).Trim();
        if (current is not (Paths.LinuxContext or Paths.WindowsContext)) await Shell.Check(Paths.DockerCli, "context", "use", withLinux ? Paths.LinuxContext : Paths.WindowsContext);
        log(withLinux && withWindows ? "Docker contexts: linux (default), win" : $"Docker context: {(withLinux ? "linux" : "win")}");
    }

    public static async Task AddContext(string name, string host)
    {
        var inspect = await Shell.Run(Paths.DockerCli, "context", "inspect", name, "--format", "{{.Endpoints.docker.Host}}");
        if (inspect.ExitCode == 0 && inspect.Output.Trim() == host) return;
        string[] args = ["context", inspect.ExitCode == 0 ? "update" : "create", name, "--docker", $"host={host}"];
        // docker replaces meta.json by renaming a new one over it, which Windows refuses while another docker process, such
        // as the dashboard, has it open.
        for (var attempt = 1; attempt < 4; attempt++)
        {
            var r = await Shell.Run(Paths.DockerCli, args);
            if (r.ExitCode == 0) return;
            if (!(r.Error + r.Output).Contains("Access is denied", StringComparison.OrdinalIgnoreCase)) break;
            await Task.Delay(TimeSpan.FromSeconds(attempt));
        }
        await Shell.Check(Paths.DockerCli, args);
    }

    // The docker command must not be left pointing at an engine that is gone.
    public static async Task RemoveContext(string name, string fallback, Action<string> log)
    {
        if (!File.Exists(Paths.DockerCli)) return;
        if ((await Shell.Run(Paths.DockerCli, "context", "show")).Output.Trim() == name)
        {
            await Shell.Run(Paths.DockerCli, "context", "use", fallback);
            log($"The docker context is now {fallback}");
        }
        await Shell.Run(Paths.DockerCli, "context", "rm", "-f", name);
    }

    public static async Task EnableLinuxEngine(ComponentReleases releases, Action<string> log)
    {
        await SetupDistro(releases, log, null);
        await ApplyGuest(new WslDistro(ProcessRunner.Instance), log);
        await AddContext(Paths.LinuxContext, Paths.LinuxHost);
    }

    public static async Task DisableLinuxEngine(Action<string> log, bool removeData)
    {
        await RemoveContext(Paths.LinuxContext, Paths.WindowsContext, log);
        var distro = new WslDistro(ProcessRunner.Instance);
        if (!await distro.Exists()) return;
        if (removeData)
        {
            await distro.Unregister();
            log($"Removed the '{distro.Name}' WSL distro with its Linux images and containers");
        }
        else log($"The '{distro.Name}' WSL distro is kept with your Linux images and containers; adding the Linux engine back finds them");
    }

    [GeneratedRegex(@"^dockyard-linux-\d+\.\d+\.\d+-x86_64\.tar\.gz$")]
    private static partial Regex ImageName();
}
