namespace Dockyard.InstallTests;

[Collection(MachineCollection.Name)]
[Trait("Kind", "Install")]
[Trait("Component", "Hosts.Windows")]
public sealed class WindowsUninstallTests(WindowsInstalled windows) : IClassFixture<WindowsInstalled>
{
    [InstallFact(InstallOs.Windows)]
    public async Task Uninstall_leaves_nothing_but_the_data_and_a_fresh_install_finds_it()
    {
        await windows.StartLinuxEngine();
        await windows.LinuxOk("volume", "create", "dockyard-e2e");

        await windows.Ok(windows.Cli, "uninstall");
        Assert.False(File.Exists(windows.InstalledCli));
        Assert.False(File.Exists(windows.Tray));
        Assert.Contains("dockyard", await WindowsInstalled.Distros());
        Assert.Null(WindowsInstalled.TrustedCa());
        Assert.False(await WindowsInstalled.NamesRouted(), "names no longer go to Dockyard");
        Assert.False(File.Exists(WindowsInstalled.DockerConfig) && (await File.ReadAllTextAsync(WindowsInstalled.DockerConfig)).Contains("credsStore"), "no credential store left in the config");
        Assert.False(File.Exists(WindowsInstalled.WslConfig) && (await File.ReadAllTextAsync(WindowsInstalled.WslConfig)).Contains("networkingMode=mirrored"), "our .wslconfig line is gone");

        await windows.SetupOk("--no-start");
        Assert.True(File.Exists(windows.Dashboard), "a fresh install gets the dashboard");
        await windows.StartLinuxEngine();
        await windows.LinuxOk("volume", "inspect", "dockyard-e2e");
    }
}
