namespace Dockyard.InstallTests;

// Everything but what needs an administrator happens in a throwaway home that is deleted afterwards. A sudo that refuses keeps
// the silent setup from changing /etc or installing Rosetta; DOCKYARD_INSTALL_ADMIN=1 leaves sudo alone and checks what needs
// an administrator, for a throwaway machine such as a CI runner.
public sealed class MacInstalled() : InstallFixture(InstallOs.MacOS)
{
    public static bool Admin => Gate.Flag("DOCKYARD_INSTALL_ADMIN");
    readonly Dictionary<string, string?> env = [];

    // Short: the docker socket lives under it, and unix socket paths have a limit of 104 characters.
    public string Home { get; } = Path.Combine("/tmp", "dy." + Guid.NewGuid().ToString("N")[..6]);
    public string App => Path.Combine(Home, "Applications", "Dockyard.app");
    public string MacOs => Path.Combine(App, "Contents", "MacOS");
    public string TrayApp => Path.Combine(Home, "Applications", "Dockyard Tray.app");
    public string Tray => Path.Combine(TrayApp, "Contents", "MacOS", "dockyard-tray");
    public string OwnHost => Path.Combine(Home, ".dockyard", "host", "dockyard-host");
    public string Host => File.Exists(Path.Combine(MacOs, "dockyard-host")) ? Path.Combine(MacOs, "dockyard-host") : OwnHost;
    public string Bin => Path.Combine(Home, ".dockyard", "bin");
    public string Docker => Path.Combine(Bin, "docker");
    public string InstalledCli => Path.Combine(Home, ".dockyard", "cli", "dockyard");
    public string Socket => Path.Combine(Home, ".dockyard", "run", "vm.sock");
    public override IDictionary<string, string?> ChildEnv => env;

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        if (!Active) return;
        Directory.CreateDirectory(Path.Combine(Home, "shim"));
        if (!Admin)
        {
            var sudo = Path.Combine(Home, "shim", "sudo");
            await File.WriteAllTextAsync(sudo, "#!/bin/sh\nexit 1\n");
            File.SetUnixFileMode(sudo, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        env["HOME"] = Home;
        env["PATH"] = Path.Combine(Home, "shim") + ":" + Environment.GetEnvironmentVariable("PATH");
        foreach (var name in new[] { "DOCKER_CONFIG", "DOCKER_HOST", "DOCKER_CONTEXT", "XDG_CONFIG_HOME" }) env[name] = null;
        // Homebrew installs for the whole Mac, outside this throwaway home, so the source here is Dockyard.
        await SetupOk("--without", "dashboard", "--no-start", "--source", "dockyard");
    }

    public async Task StopEngine()
    {
        if (!File.Exists(Socket)) return;
        await Sh.Run("nc", ["-U", Socket], ChildEnv, "stop\n", 30);
        await Sh.Until(() => Task.FromResult(!File.Exists(Socket)), "the engine to stop", 60);
    }

    public async Task StartEngine()
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Host, ["run", "--config", Path.Combine(Home, ".dockyard", "vm.json")]) { UseShellExecute = false, Environment = { ["HOME"] = Home } });
        await Sh.Until(async () => (await Sh.Run(Docker, ["version"], ChildEnv, null, 30)).Exit == 0, "the engine to start");
    }

    public override async ValueTask DisposeAsync()
    {
        if (!Active) return;
        await StopEngine();
        await Sh.Run("pkill", "-f", Home + "/");
        Directory.Delete(Home, true);
    }

    public async Task<bool> Exists(string path) => await Task.FromResult(File.Exists(path) || Directory.Exists(path));
}
