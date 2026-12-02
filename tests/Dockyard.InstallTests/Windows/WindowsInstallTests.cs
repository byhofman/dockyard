namespace Dockyard.InstallTests;

[Collection(MachineCollection.Name)]
[Trait("Kind", "Install")]
[Trait("Component", "Hosts.Windows")]
public sealed class WindowsInstallTests(WindowsInstalled windows) : IClassFixture<WindowsInstalled>
{
    [InstallFact(InstallOs.Windows)]
    public async Task Wrong_arguments_exit_2()
    {
        Assert.Equal(2, (await windows.Setup("--typo")).Exit);
    }

    [InstallFact(InstallOs.Windows)]
    public async Task Installs_without_the_dashboard_and_a_rerun_keeps_the_choices()
    {
        Assert.True(File.Exists(windows.InstalledCli));
        Assert.True(File.Exists(windows.Tray));
        Assert.False(File.Exists(windows.Dashboard));
        Assert.True(await windows.TrayStaysUp(), "the tray runs without the dashboard, on libraries of its own");
        Assert.Contains("dockyard", await WindowsInstalled.Distros());

        await windows.SetupOk("--no-start");
        Assert.False(File.Exists(windows.Dashboard));
        Assert.Matches(@"""StopOtherOnSwitch"":\s*false", await File.ReadAllTextAsync(WindowsInstalled.Settings));
        Assert.Contains("linux", (await windows.Ok(windows.Docker, "context", "ls", "-q")).Output);
    }
}
