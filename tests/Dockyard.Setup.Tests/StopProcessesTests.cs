using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

public sealed class StopProcessesTests
{
    [Fact]
    public async Task Stopping_an_app_by_its_path_never_stops_this_process()
    {
        var runner = new FakeRunner().Returns($"101\n{Environment.ProcessId}\n202\n");

        await runner.StopMatching("/dockyard-dashboard$");

        Assert.Equal(["pgrep -f /dockyard-dashboard$", "kill 101", "kill 202"], runner.Commands);
    }

    [Fact]
    public async Task Nothing_running_stops_nothing()
    {
        var runner = new FakeRunner().Returns("", exitCode: 1);

        await runner.StopMatching("/dockyard-tray$");

        Assert.Equal(["pgrep -f /dockyard-tray$"], runner.Commands);
    }
}

public sealed class LinuxDashboardStopTests
{
    [Theory]
    [InlineData("/usr/lib/dockyard-dashboard/dockyard-dashboard", true)]
    [InlineData("/usr/lib/dockyard-dashboard/dockyard-dashboard --section containers", true)]
    [InlineData("/usr/lib/dockyard-dashboard/dockyard-dashboard-helper", false)]
    [InlineData("/opt/other/dockyard-dashboard", false)]
    [InlineData("vim /usr/lib/dockyard-dashboard/dockyard-dashboard", false)]
    public void Setup_stops_the_installed_dashboard_with_or_without_arguments(string commandLine, bool stops) =>
        Assert.Equal(stops, System.Text.RegularExpressions.Regex.IsMatch(commandLine, LinuxLayout.DashboardProcesses));

    [Fact]
    public void A_tarball_dashboard_in_the_home_folder_stops_too() =>
        Assert.Matches(LinuxLayout.DashboardProcesses, LinuxLayout.DashboardHomeDir + "/dockyard-dashboard --section settings");

    // The pattern goes to pgrep, whose regular expressions are POSIX extended ones, not .NET's.
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    [Fact]
    public async Task Pgrep_finds_a_dashboard_started_with_arguments_and_not_what_sits_next_to_it()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "pgrep is Unix");
        Assert.SkipUnless(File.Exists("/usr/bin/pgrep") || File.Exists("/bin/pgrep"), "No pgrep");
        var folder = Path.Combine(Directory.CreateTempSubdirectory("dockyard-pgrep").FullName, "lib (1)");
        Directory.CreateDirectory(folder);
        List<System.Diagnostics.Process> started = [];
        try
        {
            // Links to sh, which takes --section as an argument where sleep would refuse to start. A link, not a copy: a file
            // just written cannot be run (ETXTBSY) while a fork elsewhere in this process still holds it open.
            foreach (var name in new[] { LinuxLayout.DashboardName, LinuxLayout.DashboardName + "2" })
            {
                File.CreateSymbolicLink(Path.Combine(folder, name), "/bin/sh");
            }
            started.Add(System.Diagnostics.Process.Start(Path.Combine(folder, LinuxLayout.DashboardName), ["-c", "sleep 30; :", "--section", "containers"]));
            started.Add(System.Diagnostics.Process.Start(Path.Combine(folder, LinuxLayout.DashboardName + "2"), ["-c", "sleep 30; :"]));
            var pattern = ProcessPatterns.Executable("/usr/lib/dockyard-dashboard/dockyard-dashboard", Path.Combine(folder, LinuxLayout.DashboardName));
            var pgrep = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("pgrep", ["-f", pattern]) { RedirectStandardOutput = true })!;
            var found = (await pgrep.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            await pgrep.WaitForExitAsync(TestContext.Current.CancellationToken);

            Assert.Equal([started[0].Id.ToString()], found);
        }
        finally
        {
            foreach (var process in started) process.Kill(entireProcessTree: true);
            Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
        }
    }
}
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed class LinuxUpdateTests
{
    static readonly Release Cli = new(new Version(2, 0, 0), "cli/2.0.0", null);
    static readonly Release Dashboard = new(new Version(2, 1, 0), "dashboard/2.1.0", null);

    [Fact]
    public void Each_app_updates_from_its_own_release_and_brings_nothing_of_the_other_along()
    {
        Assert.Equal([(Component.Dashboard, "dashboard/2.1.0")], LinuxHost.AppUpdates([(Component.Dashboard, Dashboard), (Component.Kind, null)]));
        Assert.Equal([(Component.DockyardCli, "cli/2.0.0")], LinuxHost.AppUpdates([(Component.DockyardCli, Cli)]));
        Assert.Equal([(Component.Dashboard, "dashboard/2.1.0"), (Component.DockyardCli, "cli/2.0.0")],
            LinuxHost.AppUpdates([(Component.Dashboard, Dashboard), (Component.DockyardCli, Cli)]));
        Assert.Empty(LinuxHost.AppUpdates([(Component.Dashboard, null)]));
    }

    [Fact]
    public void The_tray_updates_from_its_own_release_alone()
    {
        var tray = new Release(new Version(2, 2, 0), "tray/v2.2.0", null);
        Assert.Equal([(Component.Tray, "tray/v2.2.0")], LinuxHost.AppUpdates([(Component.Tray, tray), (Component.Kind, null)]));
        Assert.Empty(LinuxHost.AppUpdates([(Component.Tray, null)]));
    }
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class WindowsCliSourceTests
{
    [Fact]
    public void Setup_run_from_the_dockyard_command_installs_that_very_file()
    {
        var assets = Directory.CreateTempSubdirectory("dockyard-assets-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(assets, "dockyard-windows-x64.exe"), "");
            Assert.Equal(@"C:\Users\me\Downloads\dockyard-windows-x64.exe", MachineApps.CliFile(@"C:\Users\me\Downloads\dockyard-windows-x64.exe", assets));
            Assert.Equal(Path.Combine(assets, "dockyard-windows-x64.exe"), MachineApps.CliFile(null, assets));
            Assert.Null(MachineApps.CliFile(null, null));
        }
        finally { Directory.Delete(assets, recursive: true); }
    }
}

public sealed class LinuxTrayStopTests
{
    [Theory]
    [InlineData("/usr/lib/dockyard-tray/dockyard-tray", true)]
    [InlineData("/usr/lib/dockyard-tray/dockyard-tray --background", true)]
    [InlineData("/usr/lib/dockyard-tray/dockyard-tray-helper", false)]
    [InlineData("/opt/other/dockyard-tray", false)]
    [InlineData("/usr/lib/dockyard/dockyard-tray", false)]
    [InlineData("vim /usr/lib/dockyard-tray/dockyard-tray", false)]
    public void Setup_stops_the_installed_tray_and_nothing_else_of_that_name(string commandLine, bool stops) =>
        Assert.Equal(stops, System.Text.RegularExpressions.Regex.IsMatch(commandLine, LinuxLayout.TrayProcesses));

    [Fact]
    public void A_tarball_tray_in_the_home_folder_stops_too() =>
        Assert.Matches(LinuxLayout.TrayProcesses, LinuxLayout.TrayHomeDir + "/dockyard-tray --background");

    [Fact]
    public async Task Stopping_the_tray_asks_pgrep_for_the_installed_tray_only()
    {
        var runner = new FakeRunner().Returns("", exitCode: 1);

        await new LinuxComponents(runner, new LinuxRoot(runner), new HttpClient()).StopTray();

        Assert.Equal([$"pgrep -f {LinuxLayout.TrayProcesses}"], runner.Commands);
    }

    [Fact]
    public void Every_app_is_stopped_by_a_pattern_built_from_its_path()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Dockyard.slnx"))) root = Path.GetDirectoryName(root)!;
        var byHand = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("StopMatching(\"", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(root, f));
        Assert.Empty(byHand);
    }
}
