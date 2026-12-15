using Dockyard.Core;
using Dockyard.Engine;

namespace Dockyard.Hosts;

// Where Dockyard's files, links and launchd jobs are on macOS, kept free of platform annotations so they are testable anywhere.
static class MacLayout
{
    public const string Context = EngineTables.MacContext;
    public const string LaunchAgentLabel = "com.byhofman.dockyard";

    public static string Home => Paths.UserProfile;
    public static string DataDir => EngineTables.MacDataDir;
    public static string BinDir => Path.Combine(DataDir, "bin");
    public static string DockerCli => Path.Combine(BinDir, "docker");
    // Dockyard's own docker where it put one, otherwise Homebrew's.
    public static string Docker => File.Exists(DockerCli) ? DockerCli
        : Homebrew.FindPrefix() is { } prefix && File.Exists(Path.Combine(prefix, "bin", "docker")) ? Path.Combine(prefix, "bin", "docker")
        : DockerCli;
    public static string PluginDir => PluginDirIn(Environment.GetEnvironmentVariable);
    public static string PluginDirIn(Func<string, string?> env) => Path.Combine(DockerContext.ConfigDir(env), "cli-plugins");
    public static string DockerSocket => EngineTables.MacSocket;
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
    public static string CliDir => Path.Combine(DataDir, "cli");
    public static string CliExe => Path.Combine(CliDir, "dockyard");
    // Without the dashboard there is no Dockyard.app, and dockyard-host is the CLI's, in ~/.dockyard; with it, the bundle's.
    public static string OwnHostDir => Path.Combine(DataDir, "host");
    public static string OwnHelper => Path.Combine(OwnHostDir, "dockyard-host");
    // The VM files come from the engine's own release and live here whichever app is installed, so an engine release
    // reaches the Mac without an app's.
    public static string VmAssets => Path.Combine(DataDir, "vm");

    public static string LaunchAgent => Path.Combine(Home, "Library", "LaunchAgents", LaunchAgentLabel + ".plist");

    // dockyard-host runs the VM under launchd, so the engine does not depend on the tray or the dashboard being open. It is started on
    // demand, or at login when the active engine starts then, and launchd restarts it only when it failed: a stop exits 0.
    public const string HostLabel = "com.byhofman.dockyard.host";
    public static string HostAgent => Path.Combine(Home, "Library", "LaunchAgents", HostLabel + ".plist");
    public static string HostLog => Path.Combine(Home, ".dockyard", "logs", "host.log");

    // /etc/paths.d is read by every account's shells, root's too, and ~/.dockyard/bin is this user's to change. So the PATH
    // gets a folder only root can write, with a small script per command that runs this user's copy for this user alone.
    public const string SharedBinDir = "/usr/local/dockyard/bin";

    // The dockyard command: a link to the app's executable where every account's PATH already looks. A link of another app
    // is left alone when taking it back.
    public const string CliLink = "/usr/local/bin/dockyard";

    public const string DashboardName = "Dockyard Dashboard";

    public const string BundleId = "com.byhofman.dockyard";
    public const string TrayBundleId = "com.byhofman.dockyard.tray";
}
