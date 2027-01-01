namespace Dockyard.Core;

// Runs elevated. Everything per-user lives in UserSetup. The Windows engine, the apps and tools, and the trust store each
// have a class of their own; this is the order they are set up and taken down in.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static class MachineSetup
{
    // Returns true when a reboot is needed.
    // runningCli: the dockyard command that runs setup, when it is the one asking.
    public static async Task<bool> Install(ComponentReleases releases, PinnedDownloads pinned, Action<string> log, string userSid, string userName, int keepPid, bool engineOnly, IReadOnlyCollection<Component> without,
        ToolSource source, string? runningCli, IReadOnlyDictionary<Component, SemVer> versions)
    {
        InUseFiles.CleanUp(Paths.DockerDir);
        InUseFiles.CleanUp(Paths.AppDir);
        // First, so that a setup that stops halfway leaves the command that finishes it.
        await MachineApps.AddDefenderExclusions(log);
        if (InstallsCli(without)) await MachineApps.InstallCli(releases, log, MachineApps.CliFile(runningCli, releases.LocalAssets));
        else MachineApps.RemoveCli(log);
        var withWindows = !without.Contains(Component.Engine);
        var withLinux = !without.Contains(Component.LinuxEngine);
        log(InstallPhases.Start(InstallPhases.WindowsFeatures(withWindows, withLinux)));
        var reboot = withWindows && await MachineEngine.EnableContainersFeature(log);
        if (withLinux) reboot |= await InstallWsl(log);
        if (withWindows)
        {
            log(InstallPhases.Start(InstallPhases.WindowsEngine));
            await MachineEngine.Update(pinned, log, onlyIfNewer: true);
            await MachineEngine.Configure(log, userSid, userName);
        }
        else await MachineEngine.Remove(log);
        MachineApps.AddToMachinePath(Paths.DockerDir);
        await InstallTools(pinned, log, without, source, versions);
        await MachineApps.InstallCredentialHelper(pinned, log);
        log(InstallPhases.Start(InstallPhases.Dockyard));
        await InstallApps(releases, log, keepPid, tray: !without.Contains(Component.Tray), dashboard: !engineOnly);
        if (withLinux)
        {
            log(InstallPhases.Start(InstallPhases.ContainerDomains));
            await RouteDomains(log);
        }
        else await UnrouteDomains();
        MarkInstalled(Paths.InstalledMarker);
        return reboot;
    }

    public static bool InstallsCli(IReadOnlyCollection<Component> without) => !without.Contains(Component.DockyardCli);

    public static void MarkInstalled(string marker)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
        File.WriteAllText(marker, "");
    }

    static async Task InstallApps(ComponentReleases releases, Action<string> log, int keepPid, bool tray, bool dashboard)
    {
        MachineApps.StopApps(keepPid);
        Directory.CreateDirectory(Paths.AppDir);
        MachineApps.InstallHost(log, keepPid);
        if (tray) await MachineApps.InstallTray(releases, log);
        else MachineApps.RemoveTray(log);
        if (dashboard) await MachineApps.InstallDashboard(releases, log, releases.LocalAssets);
        else if (Paths.HasDashboard) MachineApps.RemoveDashboard(log);
        else log("The dashboard is not installed");
    }

    // A tool left out loses only Dockyard's copy: winget's may be the user's. One that will not install is no reason to
    // fail the rest, but docker is.
    static async Task InstallTools(PinnedDownloads pinned, Action<string> log, IReadOnlyCollection<Component> without, ToolSource source, IReadOnlyDictionary<Component, SemVer> versions)
    {
        var tools = MachineTools.For(source, pinned, versions);
        log(InstallPhases.Start(InstallPhases.DockerCli));
        if (tools.Packages is { } winget && !await winget.IsAvailable()) log("winget is not available, so the tools come from Dockyard, in Program Files");
        var kubernetes = Tools.Standalone.Any(t => !without.Contains(t.Id));
        foreach (var tool in Tools.All)
        {
            if (kubernetes && tool == Tools.Standalone[0]) log(InstallPhases.Start(InstallPhases.KubernetesTools));
            if (without.Contains(tool.Id))
            {
                await tools.RemoveDockyardCopy(log, tool);
                continue;
            }
            try { await tools.Ensure(log, tool); }
            catch (Exception e) when (tool != Tools.Docker && e is InvalidOperationException or HttpRequestException or IOException)
            {
                log($"{tool.Title} was not installed ({e.Message}); running dockyard setup again retries it");
            }
        }
    }

    // tag: the release of the CLI or the tray to put in place, the latest when there is none.
    public static async Task Update(ComponentReleases releases, PinnedDownloads pinned, Action<string> log, Component component, string? tag, int keepPid, ToolSource source, IReadOnlyDictionary<Component, SemVer> versions)
    {
        if (Tools.Find(component) is { } tool)
        {
            await MachineTools.For(source, pinned, versions).Install(log, tool);
            return;
        }
        switch (component)
        {
            case Component.Engine: await MachineEngine.Update(pinned, log, onlyIfNewer: false); break;
            // Defender's rule goes by path, and an update can bring a file that is not excluded yet.
            case Component.DockyardCli:
                await MachineApps.AddDefenderExclusions(log);
                await MachineApps.InstallCli(releases, log, null, tag);
                break;
            case Component.Tray:
                await MachineApps.AddDefenderExclusions(log);
                MachineApps.StopApps(keepPid, trayOnly: true);
                await MachineApps.InstallTray(releases, log, tag);
                Shell.StartUnelevated(Paths.AppExe);
                break;
            default: throw new ArgumentException($"{component} is not a machine component");
        }
    }

    public static async Task Uninstall(Action<string> log, int keepPid, IReadOnlyCollection<Component> keep)
    {
        bool Keeps(Component c) => keep.Contains(c);
        MachineApps.StopApps(keepPid);
        await UnrouteDomains();
        MachineTrust.UntrustCa(log);
        MachineTrust.UntrustDomains(log);
        if (!Keeps(Component.Engine))
        {
            await MachineEngine.RemoveService(log);
            await Shell.Run("powershell.exe", "-NoProfile", "-Command",
                $"Remove-MpPreference -ControlledFolderAccessAllowedApplications {Shell.PsQuote(Paths.DockerdExe)}");
        }
        var kept = KeptFiles(keep);
        var unexcluded = MachineApps.EverExcludedFromAsr.Where(f => !kept.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList();
        await Shell.Run("powershell.exe", "-NoProfile", "-Command",
            $"Remove-MpPreference -AttackSurfaceReductionOnlyExclusions {string.Join(',', unexcluded.Select(Shell.PsQuote))}");
        if (!Keeps(Component.Engine) && !Keeps(Component.LinuxEngine)) await Shell.Run("net.exe", "localgroup", "docker-users", "/delete");
        MachineApps.RemoveFromMachinePath(Paths.CommandDir);

        if (Directory.Exists(Paths.DockerDir))
        {
            log($"Removing Dockyard's files from {Paths.DockerDir}");
            var files = Directory.GetFiles(Paths.DockerDir).Concat(Directory.Exists(Paths.PluginDir) ? Directory.GetFiles(Paths.PluginDir) : []);
            foreach (var file in DockerFilesToRemove(Paths.DockerDir, files, keep))
                try { InUseFiles.MoveAside(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log($"  in use, left behind: {file}"); }
            if (Directory.Exists(Paths.PluginDir) && !Directory.EnumerateFileSystemEntries(Paths.PluginDir).Any()) Directory.Delete(Paths.PluginDir);
            if (!Directory.EnumerateFileSystemEntries(Paths.DockerDir).Any())
            {
                Directory.Delete(Paths.DockerDir);
                MachineApps.RemoveFromMachinePath(Paths.DockerDir);
            }
            else if (!kept.Any(f => f.StartsWith(Paths.DockerDir, StringComparison.OrdinalIgnoreCase))) MachineApps.RemoveFromMachinePath(Paths.DockerDir);
        }

        var keepsHost = Keeps(Component.LinuxEngine);
        if (Directory.Exists(Paths.AppDir))
        {
            log($"Removing {Paths.AppDir}{(keepsHost ? $", but for {Path.GetFileName(Paths.HostExe)}, which keeps the Linux engine running" : "")}");
            foreach (var file in RemovalOrder(Directory.GetFiles(Paths.AppDir, "*", SearchOption.AllDirectories), Paths.Self))
            {
                if (string.Equals(file, Paths.Self, StringComparison.OrdinalIgnoreCase)) continue;
                if (keepsHost && string.Equals(file, Paths.HostExe, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log($"  in use, left behind: {file}"); }
            }
            if (keepsHost)
                foreach (var dir in Directory.GetDirectories(Paths.AppDir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                    if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        }
        IReadOnlyList<string> dirs = keepsHost ? [] : [Paths.AppDir];
        // The app that runs this uninstall, either one, cannot delete itself, so a process of its own does once it has exited.
        if (Path.GetFullPath(Paths.Self).StartsWith(Path.TrimEndingDirectorySeparator(Paths.AppDir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            DeleteAfterExit(Paths.Self, dirs);
            log($"{Paths.Self} goes once this app has finished");
        }
        else if (!keepsHost)
            try { if (Directory.Exists(Paths.AppDir)) Directory.Delete(Paths.AppDir, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log($"  in use, left behind: {Paths.AppDir}"); }
        log($"Windows images and containers under {Path.GetDirectoryName(Paths.DaemonConfigDir)} were left in place");
    }

    // The files a kept component needs to keep working: Defender's exclusions for them stay too.
    static IReadOnlyList<string> KeptFiles(IReadOnlyCollection<Component> keep) =>
    [
        .. keep.Contains(Component.Engine) ? [Paths.DockerdExe] : Array.Empty<string>(),
        .. keep.Contains(Component.LinuxEngine) ? [Paths.HostExe] : Array.Empty<string>(),
        .. keep.Contains(Component.DockerCli) ? [Paths.DockerExe, Paths.CredentialHelper] : Array.Empty<string>(),
        .. MachineApps.Plugins.Where(p => keep.Contains(p.Component)).Select(p => Path.Combine(Paths.PluginDir, p.File)),
        .. Tools.Standalone.Where(t => keep.Contains(t.Id)).SelectMany(t => Winget.MachineFiles(t).Append(Paths.ToolExe(t))),
    ];

    // Only what Dockyard put in the Docker folder, by the component it belongs to: docker and its credential helpers, the
    // compose and buildx plugins, kind, kubectl and helm, and every other file at the top for the Windows engine. Other
    // plugins and folders, such as one Docker Desktop left, are not Dockyard's.
    internal static IReadOnlyList<string> DockerFilesToRemove(string dockerDir, IEnumerable<string> files, IReadOnlyCollection<Component> keep)
    {
        var pluginDir = Path.Combine(dockerDir, "cli-plugins");
        Component? Owner(string file)
        {
            var name = Path.GetFileName(file);
            if (string.Equals(Path.GetDirectoryName(file), pluginDir, StringComparison.OrdinalIgnoreCase))
                return MachineApps.Plugins.Where(p => p.File.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(p => (Component?)p.Component).FirstOrDefault();
            if (!string.Equals(Path.GetDirectoryName(file), Path.TrimEndingDirectorySeparator(dockerDir), StringComparison.OrdinalIgnoreCase)) return null;
            if (name.Equals("docker.exe", StringComparison.OrdinalIgnoreCase) || name.StartsWith("docker-credential", StringComparison.OrdinalIgnoreCase))
                return Component.DockerCli;
            if (Tools.Standalone.FirstOrDefault(t => name.Equals(t.Command + ".exe", StringComparison.OrdinalIgnoreCase)) is { } tool) return tool.Id;
            return Component.Engine;
        }
        return files.Where(f => Owner(f) is { } owner && !keep.Contains(owner)).ToList();
    }

    static void DeleteAfterExit(string file, IEnumerable<string> dirs)
    {
        var quoted = Shell.PsQuote(file);
        var script = $"for ($i = 0; $i -lt 60 -and (Test-Path -LiteralPath {quoted}); $i++) {{ Remove-Item -LiteralPath {quoted} -Force -ErrorAction SilentlyContinue; if (Test-Path -LiteralPath {quoted}) {{ Start-Sleep 1 }} }}; "
            + string.Join("; ", dirs.Select(d => $"Remove-Item -LiteralPath {Shell.PsQuote(d)} -Recurse -Force -ErrorAction SilentlyContinue"));
        Shell.Spawn("powershell.exe", "-NoProfile", "-NonInteractive", "-Command", script).Dispose();
    }

    // The app that runs the uninstall last: it is what finishes an uninstall that stopped halfway.
    public static IEnumerable<string> RemovalOrder(IEnumerable<string> files, string running) =>
        files.OrderBy(f => string.Equals(f, running, StringComparison.OrdinalIgnoreCase));

    public static async Task SetComponent(ComponentReleases releases, PinnedDownloads pinned, Action<string> log, Component component, bool installed, string userSid, string userName, ToolSource source, IReadOnlyDictionary<Component, SemVer> versions, int keepPid = 0)
    {
        if (Tools.Find(component) is { } tool)
        {
            var tools = MachineTools.For(source, pinned, versions);
            if (installed) await tools.Install(log, tool);
            else await tools.Remove(log, tool);
            return;
        }
        switch (component)
        {
            // The distro and its images are the user's half, in UserSetup. Only the engine answers those names.
            case Component.LinuxEngine:
                if (installed) await RouteDomains(log);
                else await UnrouteDomains();
                break;
            case Component.Engine:
                if (!installed) { await MachineEngine.Remove(log); break; }
                if (await MachineEngine.EnableContainersFeature(log)) log("Windows has to restart before the Windows engine can run");
                await MachineEngine.Update(pinned, log, onlyIfNewer: true);
                await MachineEngine.Configure(log, userSid, userName);
                break;
            case Component.Tray:
                MachineApps.StopApps(keepPid, trayOnly: true);
                if (installed) await MachineApps.InstallTray(releases, log);
                else MachineApps.RemoveTray(log);
                break;
            case Component.DockyardCli:
                if (!installed) { MachineApps.RemoveCli(log); break; }
                await MachineApps.AddDefenderExclusions(log);
                await MachineApps.InstallCli(releases, log, MachineApps.CliFile(null, releases.LocalAssets));
                break;
            default: throw new ArgumentException($"{component} cannot be changed here");
        }
    }

    public static async Task UpdateDashboard(ComponentReleases releases, Action<string> log, string? tag, int keepPid)
    {
        MachineApps.StopApps(keepPid, dashboardOnly: true);
        await MachineApps.AddDefenderExclusions(log);
        await MachineApps.InstallDashboard(releases, log, null, tag);
    }

    public static async Task SetDashboard(ComponentReleases releases, Action<string> log, bool installed, int keepPid)
    {
        MachineApps.StopApps(keepPid, dashboardOnly: true);
        if (installed) await MachineApps.InstallDashboard(releases, log, releases.LocalAssets);
        else MachineApps.RemoveDashboard(log);
    }

    static readonly string[] DomainZones = [LocalCa.Zone];

    static async Task RouteDomains(Action<string> log)
    {
        var r = await Shell.Run("powershell.exe", "-NoProfile", "-Command", NrptRules.Set(DomainZones, DomainRelay.Address));
        log(r.ExitCode == 0 ? $"Windows asks Dockyard about names under {string.Join(", ", DomainZones)}" : $"Container domains were not set up ({r.Error.Trim()})");
    }

    // Declared domains' rules go too, found by their comment whatever domains the settings still name.
    static async Task UnrouteDomains() => await Shell.Run("powershell.exe", "-NoProfile", "-Command", NrptRules.RemoveAll(DomainZones));

    // A declared domain's names go to dockyard-host's resolver as dockyard.internal's do, under a comment of their own.
    public static async Task RouteDeclaredDomain(Action<string> log, string domain)
    {
        var r = await Shell.Run("powershell.exe", "-NoProfile", "-Command", NrptRules.Declare(domain, DomainRelay.Address));
        if (r.ExitCode != 0) throw new InvalidOperationException($"Windows was not told to ask Dockyard about names under {domain} ({r.Error.Trim()})");
        log($"Windows asks Dockyard about names under {domain}");
    }

    public static async Task UnrouteDeclaredDomain(string domain) =>
        await Shell.Run("powershell.exe", "-NoProfile", "-Command", NrptRules.Undeclare(domain));

    // Returns true when a reboot has to finish the WSL install.
    static async Task<bool> InstallWsl(Action<string> log)
    {
        if ((await Shell.Run("wsl.exe", "--status")).ExitCode == 0) { log("WSL is ready"); return false; }

        log("Installing WSL");
        var install = await Shell.Run("wsl.exe", "--install", "--no-distribution");
        if (install.ExitCode is not (0 or Elevation.RebootExitCode))
            throw new InvalidOperationException($"wsl --install failed ({install.ExitCode}): {(install.Error + install.Output).Replace("\0", "").Trim()}");

        if (install.ExitCode == 0 && (await Shell.Run("wsl.exe", "--status")).ExitCode == 0) { log("WSL is ready"); return false; }
        log("WSL is installed; a restart finishes it");
        return true;
    }
}
