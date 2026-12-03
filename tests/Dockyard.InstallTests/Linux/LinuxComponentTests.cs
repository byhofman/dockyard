namespace Dockyard.InstallTests;

[Collection(MachineCollection.Name)]
[Trait("Kind", "Install")]
[Trait("Component", "Hosts.Linux")]
public sealed class LinuxComponentTests(LinuxInstalled linux) : IClassFixture<LinuxInstalled>
{
    [InstallFact(InstallOs.Linux)]
    public async Task The_dashboard_is_added_and_removed_and_the_tray_and_its_libraries_stay()
    {
        await linux.Ok("sudo", linux.Cli, "component", "add", "dashboard");
        Assert.True(File.Exists($"{LinuxInstalled.DashboardDir}/dockyard-dashboard"));
        Assert.True(File.Exists($"{LinuxInstalled.DashboardDir}/libSkiaSharp.so"), "with its libraries");
        await linux.SetupOk("--no-start");
        Assert.True(File.Exists($"{LinuxInstalled.DashboardDir}/dockyard-dashboard"), "a rerun keeps it");
        await linux.Ok("sudo", linux.Cli, "component", "remove", "dashboard");
        Assert.False(File.Exists($"{LinuxInstalled.DashboardDir}/dockyard-dashboard"));
        Assert.True(File.Exists($"{LinuxInstalled.TrayDir}/dockyard-tray"));
        Assert.True(File.Exists($"{LinuxInstalled.TrayDir}/libSkiaSharp.so"), "and the libraries it links");
    }

    [InstallFact(InstallOs.Linux)]
    public async Task The_tray_is_a_package_of_its_own_that_comes_and_goes_alone()
    {
        async Task<bool> TrayPackaged() => (await Sh.Run("dpkg", "-s", "dockyard-tray")).Output.Contains("Status: install ok");
        Assert.True(await TrayPackaged());
        Assert.False(File.Exists($"{LinuxInstalled.AppDir}/dockyard-tray"), "not inside the command's package");
        await linux.Ok("sudo", linux.Cli, "component", "remove", "tray");
        Assert.False(await TrayPackaged());
        Assert.True(File.Exists($"{LinuxInstalled.AppDir}/dockyard-cli"), "the command stays");
        await linux.SetupOk("--no-start");
        Assert.False(await TrayPackaged(), "it stays gone on a rerun");
        await linux.Ok("sudo", linux.Cli, "component", "add", "tray");
        Assert.True(await TrayPackaged());
    }

    [InstallFact(InstallOs.Linux)]
    public async Task A_component_goes_and_comes_back_and_the_engine_is_required()
    {
        // By the package: this runner also has a compose of its own outside any package.
        async Task<bool> ComposeInstalled() => (await Sh.Run("dpkg", "-s", "docker-compose-plugin")).Output.Contains("Status: install ok");
        await linux.Ok("sudo", linux.Cli, "component", "remove", "compose");
        Assert.False(await ComposeInstalled());
        await linux.SetupOk("--no-start");
        Assert.False(await ComposeInstalled(), "it stays gone on a rerun");
        await linux.Ok("sudo", linux.Cli, "component", "add", "compose");
        Assert.True(await ComposeInstalled());
        Assert.Equal(2, (await linux.Setup("--no-start", "--without", "linux-engine")).Exit);
    }

    [InstallFact(InstallOs.Linux)]
    public async Task The_dashboard_installs_on_its_own_without_the_dockyard_command()
    {
        Assert.SkipWhen(linux.Assets is null, "Needs DOCKYARD_ASSETS, where the dashboard's tarball is");
        await linux.Ok("sudo", linux.Cli, "uninstall");
        var unpack = Directory.CreateTempSubdirectory("dashboard-").FullName;
        try
        {
            var tarball = Directory.GetFiles(linux.Assets!, "dockyard-dashboard-*-linux-x64.tar.gz").Single();
            await Sh.Ok("tar", "-xzf", tarball, "-C", unpack);
            await Sh.Ok("sudo", Path.Combine(unpack, "dockyard-dashboard", "dockyard-dashboard"), "--setup", "--silent", "--no-start", "--without", "cli");
            Assert.True(File.Exists($"{LinuxInstalled.DashboardDir}/dockyard-dashboard"));
            Assert.False(File.Exists($"{LinuxInstalled.DashboardDir}/dockyard-tray"), "the tray is a package of its own");
            Assert.False(File.Exists("/usr/bin/dockyard"), "no dockyard command");
            Assert.True(File.Exists(LinuxInstalled.Marker), "setup ran");
        }
        finally { Directory.Delete(unpack, true); }
        await linux.SetupOk("--no-start");
    }
}
