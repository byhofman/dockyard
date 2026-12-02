namespace Dockyard.InstallTests;

[Collection(MachineCollection.Name)]
[Trait("Kind", "Install")]
[Trait("Component", "Hosts.Mac")]
public sealed class MacInstallTests(MacInstalled mac) : IClassFixture<MacInstalled>
{
    [InstallFact(InstallOs.MacOS)]
    public async Task Wrong_arguments_exit_2()
    {
        Assert.Equal(2, (await mac.Setup("--typo")).Exit);
    }

    [InstallFact(InstallOs.MacOS)]
    public async Task Installs_without_the_dashboard_and_a_rerun_keeps_the_choices_and_the_data()
    {
        Assert.True(File.Exists(mac.Tray), "the tray is an app of its own");
        Assert.NotEmpty(Directory.GetFiles(Path.GetDirectoryName(mac.Tray)!, "*.dylib"));
        Assert.False(Directory.Exists(mac.App), "no dashboard, so no Dockyard.app");
        Assert.True(File.Exists(mac.InstalledCli), "the command is an app of its own, not in a bundle");
        Assert.True(File.Exists(mac.OwnHost), "the engine's parts are the command's");
        Assert.True(File.Exists(mac.Docker));
        var vm = await File.ReadAllTextAsync(Path.Combine(mac.Home, ".dockyard", "vm.json"));
        Assert.Contains(Path.Combine(mac.Home, ".dockyard", "vm", "kernel"), vm.Replace("\\/", "/"));
        Assert.Contains(mac.Tray, await File.ReadAllTextAsync(Path.Combine(mac.Home, "Library", "LaunchAgents", "com.byhofman.dockyard.plist")));
        Assert.Equal("dockyard", (await mac.Ok(mac.Docker, "context", "show")).Output);
        Assert.Contains("com.apple.security.virtualization", (await Sh.Run("codesign", "-d", "--entitlements", "-", mac.OwnHost)).Output);
        await mac.Ok("codesign", "--verify", "--strict", mac.TrayApp);
        await mac.Ok(mac.Tray, "--version");
        await mac.Ok(mac.InstalledCli, "--version");

        var marker = Path.Combine(mac.Home, ".dockyard", "marker");
        var disk = Path.Combine(mac.Home, ".dockyard", "data.img");
        await File.WriteAllTextAsync(marker, "kept");
        var before = (await Sh.Ok("ls", "-i", disk)).Output;
        await mac.SetupOk("--no-start");
        Assert.False(File.Exists(Path.Combine(mac.MacOs, "Dockyard Dashboard")), "still no dashboard");
        Assert.True(File.Exists(marker));
        Assert.Equal(before, (await Sh.Ok("ls", "-i", disk)).Output);
    }
}
