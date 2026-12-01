namespace Dockyard.InstallTests;

public sealed class LinuxInstalled() : InstallFixture(InstallOs.Linux)
{
    public const string AppDir = "/usr/lib/dockyard";
    public const string DashboardDir = "/usr/lib/dockyard-dashboard";
    public const string TrayDir = "/usr/lib/dockyard-tray";
    public const string Marker = "/etc/dockyard/installed";
    static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static readonly string CaFolder = Path.Combine(Home, ".config", "Dockyard", "ca");

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        if (!Active) return;
        // GitHub's runner image comes with a kind of its own in /usr/local/bin, which Dockyard would rightly leave alone.
        if (Gate.Flag("GITHUB_ACTIONS")) await Sudo("rm", "-f", "/usr/local/bin/kind");
        await SetupOk("--with", "tray", "--without", "dashboard", "--no-start");
        // docker works in this session without signing out: the socket is recreated with an ACL for this user.
        await Sudo("systemctl", "stop", "docker.service", "docker.socket");
        await Sudo("systemctl", "start", "docker.socket");
    }

    public static Task<Result> Sudo(params string[] args) => Sh.Run("sudo", args);

    public static async Task<Result> SudoOk(params string[] args)
    {
        var result = await Sudo(args);
        Assert.True(result.Exit == 0, $"sudo {string.Join(' ', args)}: {result}");
        return result;
    }

    public static Task<Result> Docker(params string[] args) => Sh.Run("docker", args);

    public static async Task<Result> DockerOk(params string[] args)
    {
        var result = await Docker(args);
        Assert.True(result.Exit == 0, $"docker {string.Join(' ', args)}: {result}");
        return result;
    }

    public static async Task<string> Http(string url, int seconds = 15, params string[] extra) =>
        (await Sh.Run("curl", ["-s", "-o", "/dev/null", "-w", "%{http_code}", "--max-time", seconds.ToString(), .. extra, url])).Output;
}
