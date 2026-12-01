using System.Text.RegularExpressions;
using Dockyard.Core;
using Dockyard.Engine;

namespace Dockyard.Hosts;

// Paths and generated files for macOS, kept free of platform annotations so they are testable anywhere.
static class MacLayout
{
    public const string Context = "dockyard";
    public const string LaunchAgentLabel = "com.byhofman.dockyard";
    public static Release Cli => Pinned.Docker("mac", "aarch64", "tgz");
    public static Release Compose => Pinned.Compose("docker-compose-darwin-aarch64");
    public static Release Buildx => Pinned.Buildx("darwin-arm64");
    public static Release CredentialHelperRelease => Pinned.CredentialHelper("osxkeychain", "darwin-arm64");
    // The VM's network; dockyard-host looks for it here when its own folder has none.
    public static Release GvproxyRelease => Pinned.Gvproxy("gvproxy-darwin");

    public static string Home => Paths.UserProfile;
    public static string DataDir => Path.Combine(Home, ".dockyard");
    public static string BinDir => Path.Combine(DataDir, "bin");
    public static string DockerCli => Path.Combine(BinDir, "docker");
    // Dockyard's own docker where it put one, otherwise Homebrew's.
    public static string Docker => File.Exists(DockerCli) ? DockerCli
        : Homebrew.FindPrefix() is { } prefix && File.Exists(Path.Combine(prefix, "bin", "docker")) ? Path.Combine(prefix, "bin", "docker")
        : DockerCli;
    public static string PluginDir => Path.Combine(Home, ".docker", "cli-plugins");
    public static string DockerSocket => Path.Combine(DataDir, EngineEndpoints.MacEngineSocketName);
    public static string ControlSocket => Path.Combine(DataDir, "run", "vm.sock");
    public static string VmConfig => Path.Combine(DataDir, "vm.json");
    public static string PluginLinksDir => Path.Combine(DataDir, "plugin-links");
    public static string PreviousContextFile => Path.Combine(DataDir, "previous-context");
    public static string CredentialStoreMarker => Path.Combine(DataDir, "credential-store");
    public static string EngineConfigFile => Path.Combine(DataDir, "engine", "daemon.json");
    public static string RootRelease => Path.Combine(DataDir, "root-release");
    public static string CredentialHelper => Path.Combine(BinDir, "docker-credential-osxkeychain");
    public static string Gvproxy => Path.Combine(BinDir, "gvproxy");
    public const string SystemSocket = EngineEndpoints.EngineSocket;
    public static string LoginKeychain => Path.Combine(Home, "Library", "Keychains", "login.keychain-db");
    public const string DomainResolver = "/etc/resolver/dockyard.internal";
    public const int DomainDnsPort = GuestAddresses.MacDomainDnsPort;
    public const string SocketDaemonLabel = "com.byhofman.dockyard.socket";
    public const string SocketDaemon = "/Library/LaunchDaemons/" + SocketDaemonLabel + ".plist";
    public const string LoopbackDaemonLabel = "com.byhofman.dockyard.loopback";
    public const string LoopbackDaemon = "/Library/LaunchDaemons/" + LoopbackDaemonLabel + ".plist";
    // Where container domains resolve to on this Mac; dockyard-host relays its ports 80 and 443 into the VM.
    public const string DomainAddress = GuestAddresses.HostLoopbackAddress;
    public static string UserSocketLink => Path.Combine(Home, ".docker", "run", "docker.sock");
    public static string TestcontainersFile => Path.Combine(Home, ".testcontainers.properties");
    public static string TestcontainersLine => $"docker.host=unix://{DockerSocket}";
    public static string UserApplications => Path.Combine(Home, "Applications");

    // Each app with a window or an icon is a bundle of its own: Dockyard.app is the dashboard, with the engine's parts, and
    // Dockyard Tray.app the tray. The CLI is a file of its own outside both, so any of them can go without the others.
    public const string BundleName = "Dockyard.app";
    public const string TrayBundleName = "Dockyard Tray.app";
    public const string TrayExeName = "dockyard-tray";

    // Where an app belongs: where it already is when that is an Applications folder, otherwise the bundle that is installed
    // (the dashboard's disk image puts it in /Applications), and ~/Applications only for a new one.
    public static string InstallLocation(string baseDirectory, string userApplications, string? existing = null, string bundleName = BundleName)
    {
        var bundle = Bundle(baseDirectory);
        var folder = bundle is null || Path.GetFileName(bundle) != bundleName ? null : Path.GetDirectoryName(bundle);
        return folder == "/Applications" || folder == userApplications ? bundle! : existing ?? Path.Combine(userApplications, bundleName);
    }

    // The login item's bundle (the dashboard's in an install from before the tray had one), then /Applications, then
    // ~/Applications.
    public static string? ExistingBundle(string? launchAgentPlist, string userApplications, string systemApplications = "/Applications") =>
        Existing(launchAgentPlist, userApplications, systemApplications, BundleName, BundleId);

    public static string? ExistingTrayBundle(string? launchAgentPlist, string userApplications, string systemApplications = "/Applications") =>
        Existing(launchAgentPlist, userApplications, systemApplications, TrayBundleName, TrayBundleId);

    static string? Existing(string? launchAgentPlist, string userApplications, string systemApplications, string name, string id)
    {
        List<string> candidates = [];
        if (LoginItemBundle(launchAgentPlist) is { } login) candidates.Add(login);
        candidates.Add(Path.Combine(systemApplications, name));
        candidates.Add(Path.Combine(userApplications, name));
        return candidates.FirstOrDefault(b => IsBundleOf(b, id));
    }

    static string? LoginItemBundle(string? launchAgentPlist) =>
        launchAgentPlist is not null && Regex.Match(launchAgentPlist, @"<string>([^<]+\.app)/Contents/MacOS/[^</]+</string>") is { Success: true } login
            ? login.Groups[1].Value : null;

    static string? LoginItemHere() => File.Exists(LaunchAgent) ? File.ReadAllText(LaunchAgent) : null;
    static string? ExistingBundleHere() => ExistingBundle(LoginItemHere(), UserApplications);

    // The dashboard's bundle is updated as a whole; the tray's is a component of its own.
    public static Release? BundleUpdate(IEnumerable<(Component Component, Release? Release)> batch) =>
        batch.Where(c => c.Component == Component.Dashboard).Select(c => c.Release).FirstOrDefault(r => r is not null);

    public static string BundleLocation => InstallLocation(AppContext.BaseDirectory, UserApplications, ExistingBundleHere());
    public static string TrayBundle => InstallLocation(AppContext.BaseDirectory, UserApplications, ExistingTrayBundle(LoginItemHere(), UserApplications), TrayBundleName);

    // The files of the dashboard's bundle that is or will be installed. The bare dockyard-macos-arm64 a one-liner downloads
    // is no bundle, and it installs into ~/Applications like any other run.
    public static string AppBase => AppBaseFor(AppContext.BaseDirectory, UserApplications, ExistingBundleHere());
    public static string AppBaseFor(string baseDirectory, string userApplications, string? existing = null) =>
        Path.Combine(InstallLocation(baseDirectory, userApplications, existing), "Contents", "MacOS");

    public static string TrayBase => Path.Combine(TrayBundle, "Contents", "MacOS");
    public static string InstalledExe => Path.Combine(TrayBase, TrayExeName);
    public static string CliDir => Path.Combine(DataDir, "cli");
    public static string CliExe => Path.Combine(CliDir, "dockyard");
    public static bool IsInstalled(Func<string, bool> exists) =>
        exists(VmConfig) && exists(Docker) && ThisApp.EitherInstalled(exists, CliExe, Path.Combine(AppBase, DashboardName));

    // Before the tray had a bundle of its own it was the dashboard's executable, named Dockyard; such a bundle is replaced
    // whole, which also stops that tray.
    public const string EmbeddedTrayName = "Dockyard";
    public static bool EmbedsTray(Func<string, bool> exists, string appBase) => exists(Path.Combine(appBase, EmbeddedTrayName));

    // pgrep -f and pkill -f match an extended regular expression anywhere in the whole command line.
    public static string ProcessPattern(string executable) => "^" + EreEscape(executable) + "( |$)";

    // A bundle's dashboard, and the tray of a bundle from before the tray had its own, but never its dockyard-host. With the
    // whole command line to match, a space ends the name, so the old tray's bare "Dockyard" is asked for only where it is.
    public static string BundleAppsPattern(string bundle, Func<string, bool> exists)
    {
        var macos = bundle + "/Contents/MacOS/";
        string[] names = EmbedsTray(exists, macos) ? [DashboardName, EmbeddedTrayName] : [DashboardName];
        return "^" + EreEscape(macos) + "(" + string.Join('|', names.Select(EreEscape)) + ")( |$)";
    }

    static string EreEscape(string text) => Regex.Replace(text, @"[\\.\[\]()*+?{}|^$]", @"\$0");

    // Without the dashboard there is no Dockyard.app, and the engine's parts are the CLI's: dockyard-host and the VM files
    // in ~/.dockyard. With the dashboard's bundle its own come first.
    public static string OwnHostDir => Path.Combine(DataDir, "host");
    public static string OwnHelper => Path.Combine(OwnHostDir, "dockyard-host");
    public static string OwnAssets => Path.Combine(DataDir, "vm");
    public static string HelperWhere(Func<string, bool> exists, string appBase) =>
        exists(Path.Combine(appBase, "dockyard-host")) ? Path.Combine(appBase, "dockyard-host") : OwnHelper;
    public static string AssetsWhere(Func<string, bool> directoryExists, string appBase)
    {
        var resources = Path.GetFullPath(Path.Combine(appBase, "..", "Resources", "vm"));
        return directoryExists(resources) ? resources
            : directoryExists(Path.Combine(appBase, "vm")) ? Path.Combine(appBase, "vm")
            : OwnAssets;
    }
    public static string Helper => HelperWhere(File.Exists, AppBase);
    public static string Assets => AssetsWhere(Directory.Exists, AppBase);
    public static bool HasBundleHelper => File.Exists(Path.Combine(AppBase, "dockyard-host"));

    // Each from the release of the component that owns it: Dockyard.app the dashboard's, Dockyard Tray.app the tray's, the
    // command and dockyard-host the CLI's, and the VM files the engine's.
    public const string BundleZip = @"^Dockyard-[\d.]+-macos\.zip$";
    public const string TrayZip = @"^Dockyard-Tray-[\d.]+-macos\.zip$";
    public const string CliAsset = @"^dockyard-macos-arm64$";
    public const string HostAsset = @"^dockyard-host-macos-arm64$";

    // The running app goes last, so that it is there to finish an uninstall that stopped halfway.
    public static IReadOnlyList<string> AppFilesToRemove(IReadOnlyList<string> bundles, string running)
    {
        string[] all = [BinDir, OwnHostDir, OwnAssets, .. bundles, CliDir];
        return [.. all.OrderBy(path => running.StartsWith(path + "/", StringComparison.Ordinal))];
    }
    public static string LaunchAgent => Path.Combine(Home, "Library", "LaunchAgents", LaunchAgentLabel + ".plist");

    // dockyard-host runs the VM under launchd, so the engine does not depend on the tray or the dashboard being open. It is started on
    // demand, or at login when the active engine starts then, and launchd restarts it only when it failed: a stop exits 0.
    public const string HostLabel = "com.byhofman.dockyard.host";
    public static string HostAgent => Path.Combine(Home, "Library", "LaunchAgents", HostLabel + ".plist");
    public static string HostLog => Path.Combine(Home, ".dockyard", "logs", "host.log");

    public static string HostAgentPlist(string helper, string config, bool atLogin) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>Label</key>
            <string>{HostLabel}</string>
            <key>ProgramArguments</key>
            <array>
                <string>{Escape(helper)}</string>
                <string>run</string>
                <string>--config</string>
                <string>{Escape(config)}</string>
            </array>
            <key>RunAtLoad</key>
            <{(atLogin ? "true" : "false")}/>
            <key>KeepAlive</key>
            <dict>
                <key>SuccessfulExit</key>
                <false/>
            </dict>
            <key>StandardErrorPath</key>
            <string>{Escape(HostLog)}</string>
            <key>ProcessType</key>
            <string>Interactive</string>
        </dict>
        </plist>
        """;

    // bootout first only when the plist changed: a loaded job keeps the definition it was loaded with.
    public static string StartHost(bool changed) =>
        (changed ? $"launchctl bootout gui/$(id -u)/{HostLabel} 2>/dev/null; " : "")
        + $"launchctl bootstrap gui/$(id -u) {Quote(HostAgent)} 2>/dev/null; launchctl kickstart gui/$(id -u)/{HostLabel}";
    public static string RemoveHost => $"launchctl bootout gui/$(id -u)/{HostLabel} 2>/dev/null; rm -f {Quote(HostAgent)}";

    static string Quote(string s) => "'" + s.Replace("'", "'\\''") + "'";

    public static string LaunchAgentPlist(string exe) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>Label</key>
            <string>{LaunchAgentLabel}</string>
            <key>ProgramArguments</key>
            <array>
                <string>{Escape(exe)}</string>
            </array>
            <key>RunAtLoad</key>
            <true/>
            <key>ProcessType</key>
            <string>Interactive</string>
        </dict>
        </plist>

        """.ReplaceLineEndings("\n");

    public enum SocketUse { Free, Ours, SomeoneElse }

    // Nothing here takes the path from another Docker app: its link stays, even one that points at nothing while that app is stopped.
    public static SocketUse SystemSocketUse(string? linkTarget, bool exists, string ourSocket) =>
        linkTarget == ourSocket ? SocketUse.Ours
        : linkTarget is null && !exists ? SocketUse.Free
        : SocketUse.SomeoneElse;

    // macOS clears /var/run at every boot, so one link made at install would be gone after the first restart.
    public static string SocketDaemonPlist(string ourSocket)
    {
        var link = $"[ -e {SystemSocket} ] || [ -L {SystemSocket} ] || ln -s {Shell.ShQuote(ourSocket)} {SystemSocket}";
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
                <key>Label</key>
                <string>{SocketDaemonLabel}</string>
                <key>ProgramArguments</key>
                <array>
                    <string>/bin/sh</string>
                    <string>-c</string>
                    <string>{Escape(link)}</string>
                </array>
                <key>RunAtLoad</key>
                <true/>
            </dict>
            </plist>

            """.ReplaceLineEndings("\n");
    }

    // The content goes in the script itself: a file of this user's to copy could be changed between writing it and root
    // copying it.
    public static string InstallSocketDaemon(string plist) =>
        $"printf '%s' {Shell.ShQuote(plist)} > {SocketDaemon} && chown root:wheel {SocketDaemon} && chmod 644 {SocketDaemon} && "
        + $"(launchctl bootout system/{SocketDaemonLabel} 2>/dev/null; launchctl bootstrap system {SocketDaemon})";

    public static string RemoveSocketDaemon(string ourSocket) =>
        $"launchctl bootout system/{SocketDaemonLabel} 2>/dev/null; rm -f {SocketDaemon}; "
        + $"if [ \"$(readlink {SystemSocket})\" = {Shell.ShQuote(ourSocket)} ]; then rm -f {SystemSocket}; fi";

    // Only 127.0.0.1 is on lo0 at boot, so the domain address needs adding again after every restart.
    public static string LoopbackDaemonPlist => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>Label</key>
            <string>{LoopbackDaemonLabel}</string>
            <key>ProgramArguments</key>
            <array>
                <string>/sbin/ifconfig</string>
                <string>lo0</string>
                <string>alias</string>
                <string>{DomainAddress}</string>
                <string>up</string>
            </array>
            <key>RunAtLoad</key>
            <true/>
        </dict>
        </plist>

        """.ReplaceLineEndings("\n");

    public static string InstallLoopbackDaemon =>
        $"printf '%s' {Shell.ShQuote(LoopbackDaemonPlist)} > {LoopbackDaemon} && chown root:wheel {LoopbackDaemon} && chmod 644 {LoopbackDaemon} && "
        + $"(launchctl bootout system/{LoopbackDaemonLabel} 2>/dev/null; launchctl bootstrap system {LoopbackDaemon})";

    public static string RemoveLoopbackDaemon =>
        $"launchctl bootout system/{LoopbackDaemonLabel} 2>/dev/null; rm -f {LoopbackDaemon}; ifconfig lo0 -alias {DomainAddress} 2>/dev/null; true";

    public static string InstallDomainResolver => InstallResolver(DomainResolver);

    static string InstallResolver(string file) => $"mkdir -p /etc/resolver && printf 'nameserver 127.0.0.1\\nport {DomainDnsPort}\\n' > {file}";

    // A declared domain's name was checked by DeclaredDomains.Problem, so it is safe as a file name and in a shell.
    public static string DeclaredResolver(string domain) => $"/etc/resolver/{domain}";
    public static string InstallDeclaredResolver(string domain) => InstallResolver(DeclaredResolver(domain));

    // One administrator prompt: AppleScript runs the shell command with administrator privileges.
    public static string[] AdminShell(string command) =>
        ["-e", $"do shell script \"{command.Replace("\\", "\\\\").Replace("\"", "\\\"")}\" with administrator privileges"];

    // /etc/paths.d is read by every account's shells, root's too, and ~/.dockyard/bin is this user's to change. So the PATH
    // gets a folder only root can write, with a small script per command that runs this user's copy for this user alone.
    public const string SharedBinDir = "/usr/local/dockyard/bin";
    public static readonly string[] SharedCommands = ["docker", "kind", "kubectl", "helm", "docker-credential-osxkeychain"];

    // The dockyard command: a link to the app's executable where every account's PATH already looks. A link of another app
    // is left alone when taking it back.
    public const string CliLink = "/usr/local/bin/dockyard";
    public static string InstallCliLink(string exe) => $"mkdir -p /usr/local/bin && ln -sfn {Shell.ShQuote(exe)} {CliLink}";
    public static string RemoveCliLink => $"case \"$(readlink {CliLink})\" in */.dockyard/cli/dockyard) rm -f {CliLink} ;; esac";

    // brewBin: where Homebrew's copy is, for when the tool came from there and this user has no copy of Dockyard's.
    public static string Wrapper(string uid, string binDir, string command, string? brewBin = null) =>
        $"#!/bin/sh\n[ \"$(id -u)\" = {uid} ] || {{ echo \"{command}: this is Dockyard for another account on this Mac\" >&2; exit 127; }}\n"
        + (brewBin is null ? "" : $"[ -x {Shell.ShQuote($"{binDir}/{command}")} ] || exec {Shell.ShQuote($"{brewBin}/{command}")} \"$@\"\n")
        + $"exec {Shell.ShQuote($"{binDir}/{command}")} \"$@\"\n";

    public static string PathsEntry(string uid, string binDir, string? brewBin = null) =>
        $"mkdir -p {SharedBinDir} && chown root:wheel /usr/local/dockyard {SharedBinDir} && chmod 755 /usr/local/dockyard {SharedBinDir} && "
        + string.Concat(SharedCommands.Select(c => $"printf '%s' {Shell.ShQuote(Wrapper(uid, binDir, c, brewBin))} > {SharedBinDir}/{c} && chmod 755 {SharedBinDir}/{c} && "))
        + $"echo {SharedBinDir} > /etc/paths.d/dockyard && chmod 644 /etc/paths.d/dockyard";

    public static bool WrappersAreCurrent(string uid, string binDir, string? brewBin, string sharedBinDir = SharedBinDir) =>
        SharedCommands.All(c => File.Exists(Path.Combine(sharedBinDir, c)) && File.ReadAllText(Path.Combine(sharedBinDir, c)) == Wrapper(uid, binDir, c, brewBin));

    // The CLI comes last: it is what finishes an uninstall that stopped halfway.
    public static List<string> AdministratorUninstall(bool pathEntry, bool resolver, bool socketDaemon, bool cliLink, string ourSocket, bool loopbackDaemon = false,
        IEnumerable<string>? declaredResolvers = null)
    {
        List<string> steps = [];
        if (pathEntry) steps.Add(RemovePathsEntry);
        if (resolver) steps.Add($"rm -f {DomainResolver}");
        foreach (var file in declaredResolvers ?? []) steps.Add($"rm -f {file}");
        if (loopbackDaemon) steps.Add(RemoveLoopbackDaemon);
        if (socketDaemon) steps.Add(RemoveSocketDaemon(ourSocket));
        if (cliLink) steps.Add(RemoveCliLink);
        return steps;
    }

    public const string RemovePathsEntry = "rm -f /etc/paths.d/dockyard; rm -rf /usr/local/dockyard";

    public const string DashboardName = "Dockyard Dashboard";
    public static bool HasDashboardIn(string macosDir) => File.Exists(Path.Combine(macosDir, DashboardName));

    public static SemVer? BundleVersion(string infoPlist)
    {
        var m = Regex.Match(infoPlist, @"<key>CFBundleShortVersionString</key>\s*<string>([^<]+)</string>");
        return m.Success ? Updates.ParseOwnVersion(m.Groups[1].Value) : null;
    }

    // Another Docker app's plugin is usually a symlink into its bundle; it is put back on uninstall.
    public static void SetAsideLinkedPlugin(string plugin, string linksDir)
    {
        if (new FileInfo(plugin).LinkTarget is null) return;
        Directory.CreateDirectory(linksDir);
        var kept = Path.Combine(linksDir, Path.GetFileName(plugin));
        if (new FileInfo(kept).LinkTarget is null) File.Move(plugin, kept);
        else File.Delete(plugin);
    }

    public static void RemovePlugin(string plugin, string linksDir)
    {
        if (!Directory.Exists(Path.GetDirectoryName(plugin))) return;
        // A link is another app's, back in its place: Dockyard's own are plain files. Asking twice must not take it away.
        if (new FileInfo(plugin).LinkTarget is not null) return;
        File.Delete(plugin);
        var kept = Path.Combine(linksDir, Path.GetFileName(plugin));
        if (new FileInfo(kept).LinkTarget is not null) File.Move(kept, plugin);
    }

    public const string BundleId = "com.byhofman.dockyard";
    public const string TrayBundleId = "com.byhofman.dockyard.tray";

    // Everything that is a Dockyard app bundle, the dashboard's and the tray's: where the login item points, either
    // Applications folder, and what an interrupted install or update left next to them. A setup run from a download only
    // knows its own default otherwise.
    public static IReadOnlyList<string> InstalledBundles(string? launchAgentPlist, string userApplications, string systemApplications = "/Applications")
    {
        List<string> candidates = [];
        foreach (var folder in new[] { userApplications, systemApplications })
            foreach (var bundle in new[] { BundleName, TrayBundleName })
                candidates.AddRange(new[] { bundle, bundle + ".new", bundle + ".old" }.Select(name => Path.Combine(folder, name)));
        if (LoginItemBundle(launchAgentPlist) is { } login) candidates.Add(login);
        return candidates.Distinct().Where(b => IsBundleOf(b, BundleId) || IsBundleOf(b, TrayBundleId)).ToList();
    }

    static bool IsBundleOf(string bundle, string id)
    {
        var plist = Path.Combine(bundle, "Contents", "Info.plist");
        return File.Exists(plist) && File.ReadAllText(plist).Contains($"<string>{id}</string>", StringComparison.Ordinal);
    }

    public static string ContextToRestore(string? saved) => string.IsNullOrWhiteSpace(saved) ? "default" : saved.Trim();

    public static string? Bundle(string baseDirectory)
    {
        var contents = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(baseDirectory));
        var bundle = contents is null ? null : Path.GetDirectoryName(contents);
        return bundle is not null && bundle.EndsWith(".app", StringComparison.Ordinal) ? bundle : null;
    }

    public static string SwapScript(int pid, string newBundle, string bundle, Func<string, bool> exists) => $"""
        #!/bin/sh
        while kill -0 {pid} 2>/dev/null; do sleep 0.2; done
        pkill -f {Shell.ShQuote(BundleAppsPattern(bundle, exists))}
        rm -rf {Shell.ShQuote(bundle + ".old")}
        mv {Shell.ShQuote(bundle)} {Shell.ShQuote(bundle + ".old")} && mv {Shell.ShQuote(newBundle)} {Shell.ShQuote(bundle)} && rm -rf {Shell.ShQuote(bundle + ".old")}
        open {Shell.ShQuote(bundle)}

        """.ReplaceLineEndings("\n");

    public static SemVer? DockerVersion(string release) => release.Split('\n')
        .Where(l => l.StartsWith("DOCKER_VERSION=", StringComparison.Ordinal))
        .Select(l => Version.TryParse(l["DOCKER_VERSION=".Length..].Trim(), out var v) ? v : null)
        .FirstOrDefault();

    static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
