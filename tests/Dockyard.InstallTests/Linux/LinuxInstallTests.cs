namespace Dockyard.InstallTests;

[Collection(MachineCollection.Name)]
[Trait("Kind", "Install")]
[Trait("Component", "Hosts.Linux")]
public sealed class LinuxInstallTests(LinuxInstalled linux) : IClassFixture<LinuxInstalled>
{
    [InstallFact(InstallOs.Linux)]
    public async Task Wrong_arguments_exit_2()
    {
        Assert.Equal(2, (await linux.Setup("--typo")).Exit);
    }

    [InstallFact(InstallOs.Linux)]
    public async Task Installs_without_the_dashboard_and_a_rerun_keeps_the_choice()
    {
        Assert.True(File.Exists($"{LinuxInstalled.TrayDir}/dockyard-tray"));
        Assert.True(File.Exists($"{LinuxInstalled.AppDir}/dockyard-cli"));
        Assert.False(File.Exists($"{LinuxInstalled.DashboardDir}/dockyard-dashboard"));
        Assert.True(File.Exists(LinuxInstalled.Marker), "setup ran");
        Assert.True(File.Exists("/usr/bin/dockyard"), "dockyard is on the PATH");
        var autostart = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "autostart", "dockyard.desktop");
        Assert.Contains($"Exec=\"{LinuxInstalled.TrayDir}/dockyard-tray\"", await File.ReadAllTextAsync(autostart));
        await LinuxInstalled.DockerOk("volume", "create", "dockyard-e2e");

        await linux.SetupOk("--no-start");
        Assert.False(File.Exists($"{LinuxInstalled.DashboardDir}/dockyard-dashboard"), "still no dashboard");
        await LinuxInstalled.DockerOk("volume", "inspect", "dockyard-e2e");
    }
}
