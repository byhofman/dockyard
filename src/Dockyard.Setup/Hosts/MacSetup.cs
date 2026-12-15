using System.Runtime.Versioning;
using Dockyard.Core;

namespace Dockyard.Hosts;

// Installing and uninstalling on a Mac: the app bundle, the administrator steps, the docker context, the credential store,
// the sockets other tools look for and the login item.
[SupportedOSPlatform("macos")]
sealed class MacSetup(ICommandRunner runner, MacComponents components, MacVm vm, ToolComponents tools)
{
    public static bool RunsFromBundle => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory) == Path.TrimEndingDirectorySeparator(MacBundles.AppBase);
    static bool RunsFromTrayBundle => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory) == MacBundles.TrayBase;
    public static bool RunsFromInstallLocation => RunsFromBundle || RunsFromTrayBundle || Paths.Self == MacLayout.CliExe;

    public async Task Install(Action<string> log, InstallRequest request, IEngineHost host)
    {
        log(InstallPhases.Start(InstallPhases.Dockyard));
        var cli = !request.Without.Contains(Component.DockyardCli);
        var helperMoved = await PlaceApps(log, request.Dashboard, request.Tray, cli);

        log(InstallPhases.Start(InstallPhases.MacTools));
        if (tools.Packages is null) log("The tools come from Dockyard, in " + MacLayout.BinDir);
        else if (!await tools.Packages.IsAvailable()) log($"No Homebrew here, so the tools come from Dockyard, in {MacLayout.BinDir}");
        foreach (var tool in Tools.All)
        {
            if (request.Without.Contains(tool.Id)) await tools.RemoveDockyardCopy(log, tool);
            else await tools.Ensure(log, tool);
        }
        await FindBrewPlugins(log, tools);

        log(InstallPhases.Start(InstallPhases.Administrator));
        await AdministratorSteps(log, request.Silent, cli);
        await InstallCredentialHelper(log);
        LinkUserSocket(log);

        log(InstallPhases.Start(InstallPhases.LinuxVm));
        await InstallGvproxy(log);
        await vm.PrepareForInstall(log);
        // An engine running on a helper that moved runs from files that are gone, so it starts again on the new one.
        if (helperMoved) await vm.ApplyEngineConfiguration(log);
        else await vm.WriteEngineConfig(log);

        var dockerHost = "unix://" + MacLayout.DockerSocket;
        var exists = (await runner.Run(MacLayout.Docker, "context", "inspect", MacLayout.Context)).ExitCode == 0;
        await runner.Check(MacLayout.Docker, "context", exists ? "update" : "create", MacLayout.Context, "--docker", $"host={dockerHost}");
        var current = (await runner.Run(MacLayout.Docker, "context", "show")).Output.Trim();
        if (current.Length > 0 && current != MacLayout.Context) await File.WriteAllTextAsync(MacLayout.PreviousContextFile, current);
        await runner.Check(MacLayout.Docker, "context", "use", MacLayout.Context);
        log($"Docker context '{MacLayout.Context}' → {dockerHost}");

        if (request.Tray) await AddLoginItem(log);
        else RemoveLoginItem(log);

        if (request.TrustHttps)
        {
            log(InstallPhases.Start(InstallPhases.TrustedHttps));
            await Https.EnableInSetup(host, Settings.Load(), log, request.Silent);
        }
    }

    public static async Task AddLoginItem(Action<string> log)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(MacLayout.LaunchAgent)!);
        await File.WriteAllTextAsync(MacLayout.LaunchAgent, MacLaunchd.LaunchAgentPlist(MacBundles.InstalledExe));
        log($"{Paths.AppName} starts at login ({MacLayout.LaunchAgent})");
    }

    public static void RemoveLoginItem(Action<string> log)
    {
        if (!File.Exists(MacLayout.LaunchAgent)) return;
        File.Delete(MacLayout.LaunchAgent);
        log($"{Paths.AppName} no longer starts at login");
    }

    // The bundles are found through the login item, which the first stage removes.
    public Task Uninstall(Action<string> log, bool removeData, bool silent, IEngineHost host)
    {
        var bundles = InstalledBundles();
        return Uninstall(log, removeData, RemoveUserParts(silent, host, bundles), RemoveSystemParts, (l, data) => RemoveApp(l, data, bundles));
    }

    // The administrator step comes before the app is deleted: if it is declined or fails, the app, which is the command,
    // is still there to run the uninstall again.
    internal static async Task Uninstall(Action<string> log, bool removeData, Func<Action<string>, Task> user, Func<Action<string>, Task> system, Func<Action<string>, bool, Task> app)
    {
        await user(log);
        await system(log);
        await app(log, removeData);
    }

    // The docker context an uninstall switches back to: the one before Dockyard's, or default.
    public static string ContextToRestore(string? saved) => string.IsNullOrWhiteSpace(saved) ? "default" : saved.Trim();

    Func<Action<string>, Task> RemoveUserParts(bool silent, IEngineHost host, IReadOnlyList<string> bundles) => async log =>
    {
        await vm.Stop("uninstalling Dockyard");
        await runner.Run("/bin/sh", "-c", MacLaunchd.RemoveHost);
        var own = MacBundles.Bundle(AppContext.BaseDirectory);
        foreach (var bundle in bundles.Where(b => b != own))
            await runner.Run("/usr/bin/pkill", "-f", Path.Combine(bundle, "Contents", "MacOS") + "/");
        if (File.Exists(MacLayout.LaunchAgent)) File.Delete(MacLayout.LaunchAgent);
        if (File.Exists(MacLayout.Docker))
        {
            var previous = File.Exists(MacLayout.PreviousContextFile) ? await File.ReadAllTextAsync(MacLayout.PreviousContextFile) : null;
            await runner.Run(MacLayout.Docker, "context", "use", ContextToRestore(previous));
            await runner.Run(MacLayout.Docker, "context", "rm", "-f", MacLayout.Context);
        }
        await Https.Disable(host, Settings.Load(), log, silent);
        await DomainDeclaration.RemoveCas(host, (domain, file) => new MacTrust(runner).UntrustCa(log, file, silent, domain));
        await CredentialStore.Forget(MacLayout.CredentialStoreMarker, MacLayout.CredentialHelper, log);
        await EngineConfig.ApplyClientProxy("unix://" + MacLayout.DockerSocket, null);
        UnlinkUserSocket();
    };

    static IReadOnlyList<string> InstalledBundles() =>
        MacBundles.InstalledBundles(File.Exists(MacLayout.LaunchAgent) ? File.ReadAllText(MacLayout.LaunchAgent) : null, MacLayout.UserApplications);

    async Task RemoveSystemParts(Action<string> log)
    {
        var steps = MacScripts.AdministratorUninstall(
            pathEntry: await PathEntryIs(MacLayout.SharedBinDir),
            resolver: File.Exists(MacLayout.DomainResolver),
            socketDaemon: File.Exists(MacLayout.SocketDaemon) || SystemSocketUse() == MacLaunchd.SocketUse.Ours,
            cliLink: new FileInfo(MacLayout.CliLink).LinkTarget is not null,
            MacLayout.DockerSocket,
            loopbackDaemon: File.Exists(MacLayout.LoopbackDaemon),
            declaredResolvers: Settings.Load().DeclaredDomains.Select(MacScripts.DeclaredResolver).Where(File.Exists));
        if (steps.Count == 0) return;
        var script = string.Join(" ; ", steps);
        if ((await runner.Run("sudo", "-n", "/bin/sh", "-c", script)).ExitCode != 0
            && (await runner.Run("/usr/bin/osascript", MacScripts.AdminShell(script))).ExitCode != 0)
            throw new InvalidOperationException("The administrator step was declined or failed, so Dockyard is still installed. Run the uninstall again with an administrator's approval.");
    }

    Task RemoveApp(Action<string> log, bool removeData, IReadOnlyList<string> bundles)
    {
        foreach (var plugin in new[] { "docker-compose", "docker-buildx" })
            MacComponents.RemovePlugin(plugin);
        foreach (var path in MacBundles.AppFilesToRemove(bundles, Paths.Self))
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log($"{path} could not be removed ({e.Message}); move it to the Trash"); }
        }
        if (removeData)
        {
            if (Directory.Exists(MacLayout.DataDir)) Directory.Delete(MacLayout.DataDir, recursive: true);
            log("Removed your images and containers");
        }
        else log($"Your images and containers were kept in {Path.Combine(MacLayout.DataDir, "data.img")}");
        return Task.CompletedTask;
    }

    // The link needs an administrator: without one, the link is left pointing nowhere and the next setup or the uninstall
    // takes it back.
    public async Task LinkCli(Action<string> log, bool linked)
    {
        var script = linked ? MacScripts.InstallCliLink(MacLayout.CliExe) : MacScripts.RemoveCliLink;
        if (!linked && new FileInfo(MacLayout.CliLink).LinkTarget != MacLayout.CliExe) return;
        if ((await runner.Run("sudo", "-n", "/bin/sh", "-c", script)).ExitCode == 0
            || linked && (await runner.Run("/usr/bin/osascript", MacScripts.AdminShell(script))).ExitCode == 0) return;
        log(linked
            ? $"The dockyard command is in {MacLayout.CliExe}; running dockyard setup with an administrator's approval adds it to {MacLayout.CliLink}"
            : $"{MacLayout.CliLink} still points at the removed command; the next setup or the uninstall takes it back");
    }

    // Dockyard.app when the dashboard is wanted and is not there yet, or when setup runs from one somewhere else (a disk
    // image or a translocated copy); an installed one is otherwise the dashboard's to update. Dockyard Tray.app when the
    // tray is wanted and is not there yet. An app left out goes. The CLI goes in ~/.dockyard/cli, and without the
    // dashboard dockyard-host goes in ~/.dockyard too; the VM files always do, from the engine's release. Returns
    // whether the engine's helper moved.
    async Task<bool> PlaceApps(Action<string> log, bool dashboard, bool tray, bool cli)
    {
        var helper = MacBundles.Helper;
        var running = MacBundles.Bundle(AppContext.BaseDirectory);
        if (dashboard)
        {
            if (running is not null && Path.GetFileName(running) == MacLayout.BundleName && !RunsFromBundle) await components.PlaceBundle(log, running);
            else if (!MacComponents.HasDashboard || MacComponents.EmbedsTray) await components.PlaceBundle(log, fromBundle: null);
        }
        else await components.RemoveDashboard(log);

        if (tray && !MacComponents.HasTray) await components.PlaceTray(log);
        else if (!tray) await components.RemoveTray(log);

        if (cli) await components.PlaceCli(log);
        else MacComponents.RemoveCli(log);

        if (MacBundles.HasBundleHelper) MacComponents.RemoveOwnHost(log);
        else await components.PlaceHost(log);
        await components.EnsureEngine(log);
        return MacBundles.Helper != helper;
    }

    static MacLaunchd.SocketUse SystemSocketUse()
    {
        var info = new FileInfo(MacLayout.SystemSocket);
        return MacLaunchd.SystemSocketUse(info.LinkTarget, info.Exists, MacLayout.DockerSocket);
    }

    // Rosetta, the PATH entry and /var/run/docker.sock need an administrator. A silent setup shows no dialog: then it needs
    // passwordless sudo, and without that the rest of Dockyard still works and the log says what is left.
    async Task AdministratorSteps(Action<string> log, bool silent, bool cli)
    {
        List<string> steps = [];
        List<string> what = [];
        var rosetta = (await runner.Run("/usr/bin/arch", "-x86_64", "/usr/bin/true")).ExitCode == 0;
        if (!rosetta)
        {
            steps.Add("/usr/sbin/softwareupdate --install-rosetta --agree-to-license");
            what.Add("installing Rosetta for amd64 images");
        }
        var uid = (await runner.Check("/usr/bin/id", "-u")).Trim();
        var brewBin = Homebrew.FindPrefix() is { } prefix ? Path.Combine(prefix, "bin") : null;
        if (!File.Exists("/etc/paths.d/dockyard") || !MacScripts.WrappersAreCurrent(uid, MacLayout.BinDir, brewBin))
        {
            steps.Add(MacScripts.PathsEntry(uid, MacLayout.BinDir, brewBin));
            what.Add($"adding docker, kind, kubectl and helm to the PATH through {MacLayout.SharedBinDir}");
        }

        var socketUse = SystemSocketUse();
        var plist = MacLaunchd.SocketDaemonPlist(MacLayout.DockerSocket);
        if (socketUse == MacLaunchd.SocketUse.SomeoneElse)
            log($"{MacLayout.SystemSocket} belongs to another Docker app and stays as it is: tools that ignore docker contexts keep using that app");
        else if (!File.Exists(MacLayout.SocketDaemon) || await File.ReadAllTextAsync(MacLayout.SocketDaemon) != plist)
        {
            steps.Add(MacLaunchd.InstallSocketDaemon(plist));
            what.Add($"making {MacLayout.SystemSocket} point at Dockyard");
        }
        var cliLink = new FileInfo(MacLayout.CliLink).LinkTarget;
        if (cli && cliLink != MacLayout.CliExe)
        {
            steps.Add(MacScripts.InstallCliLink(MacLayout.CliExe));
            what.Add($"adding the dockyard command to {MacLayout.CliLink}");
        }
        else if (!cli && cliLink == MacLayout.CliExe)
        {
            steps.Add(MacScripts.RemoveCliLink);
            what.Add($"taking the dockyard command out of {MacLayout.CliLink}");
        }
        if (!File.Exists(MacLayout.DomainResolver))
        {
            steps.Add(MacScripts.InstallDomainResolver);
            what.Add("letting this Mac look up container domains");
        }
        if (!File.Exists(MacLayout.LoopbackDaemon) || await File.ReadAllTextAsync(MacLayout.LoopbackDaemon) != MacLaunchd.LoopbackDaemonPlist)
        {
            steps.Add(MacLaunchd.InstallLoopbackDaemon);
            what.Add($"giving container domains {MacLayout.DomainAddress} on this Mac");
        }
        if (steps.Count == 0) return;

        var script = string.Join(" ; ", steps);
        log("Administrator step: " + string.Join(", ", what));
        var r = silent
            ? await runner.Run("sudo", "-n", "/bin/sh", "-c", script)
            : await runner.Run("/usr/bin/osascript", MacScripts.AdminShell(script));
        if (r.ExitCode != 0)
            log($"Skipped ({(silent ? "no passwordless sudo" : "approval declined")}): {string.Join(", ", what)}. Running dockyard setup with an administrator's approval adds them; everything else works without them.");
    }

    // dockyard-host runs the VM on Apple's NAT without it, which keeps Cloudflare WARP and other DNS proxies from starting.
    async Task InstallGvproxy(Action<string> log)
    {
        try
        {
            if (IsPinnedCopy(MacLayout.Gvproxy, Pinned.Sha256Of(MacReleases.Gvproxy.DownloadUrl!))) return;
            Directory.CreateDirectory(MacLayout.BinDir);
            await components.Downloader.Download(MacReleases.Gvproxy, MacLayout.Gvproxy);
            log($"The VM's network, gvproxy {MacReleases.Gvproxy.Tag}");
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or IOException)
        {
            log($"gvproxy was not installed ({e.Message}), so the VM uses Apple's NAT and DNS proxies such as Cloudflare WARP cannot start next to it; running dockyard setup again retries it");
        }
    }

    // A copy of an earlier pin is replaced, so a Dockyard release is what moves gvproxy's version.
    static bool IsPinnedCopy(string file, string sha256)
    {
        if (!File.Exists(file)) return false;
        try { Checksums.VerifyHash(file, sha256); return true; }
        catch (InvalidOperationException) { return false; }
    }

    async Task InstallCredentialHelper(Action<string> log)
    {
        try
        {
            if (!File.Exists(MacLayout.CredentialHelper))
            {
                Directory.CreateDirectory(MacLayout.BinDir);
                await components.Downloader.Download(MacReleases.CredentialHelper, MacLayout.CredentialHelper);
            }
            // docker finds the helper through the PATH: a store it cannot find would break every docker login, also from other Docker apps.
            if (File.Exists("/etc/paths.d/dockyard"))
                await CredentialStore.Adopt(log, "osxkeychain", MacLayout.CredentialHelper, MacLayout.CredentialStoreMarker);
            else
                log("docker login does not use the Keychain until ~/.dockyard/bin is on the PATH; running dockyard setup with an administrator's approval adds it");
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or IOException)
        {
            log($"The credential store was not set up ({e.Message}); running dockyard setup again retries it");
        }
    }

    // Tools look here when /var/run/docker.sock is not theirs to use; Docker Desktop's own socket lives here too and stays.
    static void LinkUserSocket(Action<string> log)
    {
        var link = new FileInfo(MacLayout.UserSocketLink);
        if (!link.Exists && link.LinkTarget is null)
        {
            Directory.CreateDirectory(link.DirectoryName!);
            File.CreateSymbolicLink(MacLayout.UserSocketLink, MacLayout.DockerSocket);
        }
        // Testcontainers would otherwise stop using the other app that owns /var/run/docker.sock.
        if (SystemSocketUse() != MacLaunchd.SocketUse.SomeoneElse && !File.Exists(MacLayout.TestcontainersFile))
        {
            File.WriteAllText(MacLayout.TestcontainersFile, MacLayout.TestcontainersLine + "\n");
            log("Testcontainers uses Dockyard");
        }
    }

    static void UnlinkUserSocket()
    {
        if (new FileInfo(MacLayout.UserSocketLink).LinkTarget == MacLayout.DockerSocket) File.Delete(MacLayout.UserSocketLink);
        if (File.Exists(MacLayout.TestcontainersFile) && File.ReadAllText(MacLayout.TestcontainersFile).Trim() == MacLayout.TestcontainersLine)
            File.Delete(MacLayout.TestcontainersFile);
    }

    public static async Task FindBrewPlugins(Action<string> log, ToolComponents tools)
    {
        if (tools.Packages is Homebrew { CliPlugins: { } dir } && (await tools.IsManaged(Tools.Compose) || await tools.IsManaged(Tools.Buildx)))
            await DockerPlugins.AddExtraDir(log, dir);
    }

    static async Task<bool> PathEntryIs(string dir) =>
        File.Exists("/etc/paths.d/dockyard") && (await File.ReadAllTextAsync("/etc/paths.d/dockyard")).Trim() == dir;
}
