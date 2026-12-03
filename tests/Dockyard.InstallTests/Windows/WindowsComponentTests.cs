using System.Diagnostics;

namespace Dockyard.InstallTests;

[Collection(MachineCollection.Name)]
[Trait("Kind", "Install")]
[Trait("Component", "Hosts.Windows")]
public sealed class WindowsComponentTests(WindowsInstalled windows) : IClassFixture<WindowsInstalled>
{
    [InstallFact(InstallOs.Windows)]
    public async Task The_dashboard_is_added_and_removed_and_a_running_one_is_stopped()
    {
        await windows.Ok(windows.InstalledCli, "component", "add", "dashboard");
        Assert.True(File.Exists(windows.Dashboard));
        Assert.True(File.Exists(Path.Combine(WindowsInstalled.AppDir, "dashboard.files")), "with its libraries");
        Assert.Equal("Dockyard Dashboard", FileVersionInfo.GetVersionInfo(windows.Dashboard).FileDescription);

        using var running = Process.Start(windows.Dashboard)!;
        await Task.Delay(5000);
        Assert.Equal("dockyard-dashboard", running.ProcessName);
        await windows.Ok(windows.InstalledCli, "component", "remove", "dashboard");
        Assert.True(running.WaitForExit(30000), "removing it stops it");
        Assert.False(File.Exists(windows.Dashboard));
        Assert.True(File.Exists(windows.Tray));
        Assert.True(await windows.TrayStaysUp(), "the tray still runs once the dashboard and its libraries are gone");
    }

    [InstallFact(InstallOs.Windows)]
    public async Task A_component_goes_and_comes_back_and_the_last_engine_refuses()
    {
        await windows.Ok(windows.InstalledCli, "component", "remove", "kind");
        Assert.False(File.Exists(windows.Kind), "kind is gone");
        await windows.SetupOk("--no-start");
        Assert.False(File.Exists(windows.Kind), "it stays gone on a rerun");
        await windows.Ok(windows.InstalledCli, "component", "add", "kind");
        Assert.Matches(@"^kind v", (await windows.Ok(windows.Kind, "version")).Output);
        await windows.Ok(windows.Kubectl, "version", "--client");

        await windows.Ok(windows.InstalledCli, "component", "remove", "compose");
        Assert.NotEqual(0, (await Sh.Run(windows.Docker, ["compose", "version"])).Exit);
        await windows.Ok(windows.InstalledCli, "component", "add", "compose");
        await windows.Ok(windows.Docker, "compose", "version");

        Assert.Equal(2, (await windows.Setup("--no-start", "--without", "windows-engine,linux-engine")).Exit);
    }
}
