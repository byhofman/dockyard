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
