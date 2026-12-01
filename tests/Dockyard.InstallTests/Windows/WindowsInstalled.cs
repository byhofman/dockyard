using System.Diagnostics;
using System.Security.Cryptography.X509Certificates;

namespace Dockyard.InstallTests;

public sealed class WindowsInstalled() : InstallFixture(InstallOs.Windows)
{
    static readonly string ProgramFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static readonly string AppDir = Path.Combine(ProgramFiles, "Dockyard");
    public static readonly string Settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dockyard", "settings.json");
    public static readonly string DockerConfig = Path.Combine(Profile, ".docker", "config.json");
    public static readonly string WslConfig = Path.Combine(Profile, ".wslconfig");
    public string InstalledCli => Path.Combine(AppDir, "bin", "dockyard.exe");
    public string Tray => Path.Combine(AppDir, "dockyard-tray.exe");
    public string Dashboard => Path.Combine(AppDir, "dockyard-dashboard.exe");

    // winget's copy where it brought one, otherwise Dockyard's own in Program Files; looked up again after every setup.
    string Tool(string name)
    {
        var links = new[]
        {
            Path.Combine(ProgramFiles, "WinGet", "Links", name + ".exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links", name + ".exe"),
        };
        return links.FirstOrDefault(File.Exists) ?? Path.Combine(ProgramFiles, "Docker", name + ".exe");
    }

    public string Docker => Tool("docker");
    public string Kind => Tool("kind");
    public string Kubectl => Tool("kubectl");

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        if (!Active) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Settings)!);
        await File.WriteAllTextAsync(Settings, """{"StopOtherOnSwitch":false,"StartActiveAtLogon":false}""");
        await SetupOk("--without", "dashboard", "--no-start");
    }

    public Task<Result> Linux(params string[] args) => Sh.Run(Docker, ["--context", "linux", .. args]);

    public async Task<Result> LinuxOk(params string[] args)
    {
        var result = await Linux(args);
        Assert.True(result.Exit == 0, $"docker {string.Join(' ', args)}: {result}");
        return result;
    }

    public static async Task<string> Ps(string script) => (await Sh.Run("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", script])).Output;

    public async Task StartLinuxEngine()
    {
        Process.Start(new ProcessStartInfo(InstalledCli, "engine start linux") { UseShellExecute = false, CreateNoWindow = true });
        await Sh.Until(async () =>
        {
            try { return (await Sh.Run(Docker, ["--context", "linux", "version"], null, null, 30)).Exit == 0; }
            catch (TimeoutException) { return false; }
        }, "the Linux engine to answer");
    }

    // What a container printed, from its logs and not through an attached docker run.
    public async Task<string> InContainer(string command)
    {
        var id = (await LinuxOk("run", "-d", "alpine:3.24", "sh", "-c", command)).Output;
        await Linux("wait", id);
        var output = (await Linux("logs", id)).Output;
        await Linux("rm", "-f", id);
        return output;
    }

    // The tray is an AOT program that loads Skia's native libraries next to it: a missing one ends it within seconds of its start.
    public async Task<bool> TrayStaysUp(int seconds = 10)
    {
        await StopTray();
        using var started = Process.Start(Tray)!;
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        var up = !started.HasExited;
        await StopTray();
        return up;
    }

    public static Task<string> StopTray() => Ps("Get-Process dockyard-tray -ErrorAction SilentlyContinue | Stop-Process -Force");

    public static async Task<string> Distros() => (await Sh.Run("wsl.exe", ["-l", "-q"])).Output;

    public static X509Certificate2? TrustedCa()
    {
        using var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadOnly);
        return store.Certificates.FirstOrDefault(c => c.Subject.Contains("Dockyard Local CA"));
    }

    public static async Task<bool> NamesRouted() =>
        (await Ps("@(Get-DnsClientNrptRule | Where-Object { $_.Namespace -contains '.dockyard.internal' }).Count")).Trim() != "0";
}
