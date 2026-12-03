namespace Dockyard.InstallTests;

[Collection(MachineCollection.Name)]
[Trait("Kind", "Install")]
[Trait("Component", "Hosts.Mac")]
public sealed class MacComponentTests(MacInstalled mac) : IClassFixture<MacInstalled>
{
    [InstallFact(InstallOs.MacOS)]
    public async Task The_dashboard_is_added_and_removed_and_the_tray_stays()
    {
        var dashboard = Path.Combine(mac.MacOs, "Dockyard Dashboard");
        await mac.Ok(mac.InstalledCli, "component", "add", "dashboard");
        Assert.True(File.Exists(dashboard));
        await mac.Ok("codesign", "--verify", "--strict", mac.App);
        await mac.Ok(dashboard, "--version");
        Assert.False(File.Exists(mac.OwnHost), "the engine runs from Dockyard.app");
        await mac.Ok(mac.InstalledCli, "component", "remove", "dashboard");
        Assert.False(Directory.Exists(mac.App));
        Assert.True(File.Exists(mac.OwnHost), "the engine's parts are the command's again");
        Assert.True(File.Exists(mac.Tray));
    }

    [InstallFact(InstallOs.MacOS)]
    public async Task The_tray_is_added_and_removed_on_its_own()
    {
        var loginItem = Path.Combine(mac.Home, "Library", "LaunchAgents", "com.byhofman.dockyard.plist");
        await mac.Ok(mac.InstalledCli, "component", "remove", "tray");
        Assert.False(Directory.Exists(mac.TrayApp));
        Assert.False(File.Exists(loginItem));
        Assert.True(File.Exists(mac.InstalledCli), "the command stays");
        await mac.Ok(mac.InstalledCli, "component", "add", "tray");
        Assert.True(File.Exists(mac.Tray));
        Assert.Contains(mac.Tray, await File.ReadAllTextAsync(loginItem));
    }

    [InstallFact(InstallOs.MacOS)]
    public async Task A_component_goes_and_comes_back_and_the_engine_is_required()
    {
        var compose = Path.Combine(mac.Home, ".docker", "cli-plugins", "docker-compose");
        var kind = Path.Combine(mac.Bin, "kind");
        await mac.Ok(mac.InstalledCli, "component", "remove", "compose");
        Assert.False(File.Exists(compose));
        await mac.SetupOk("--no-start");
        Assert.False(File.Exists(compose), "it stays gone on a rerun");
        await mac.Ok(mac.InstalledCli, "component", "add", "compose");
        Assert.True(File.Exists(compose));

        Assert.Matches(@"^kind v", (await mac.Ok(kind, "version")).Output);
        await mac.Ok(mac.InstalledCli, "component", "remove", "kind");
        Assert.False(File.Exists(kind));
        await mac.Ok(mac.InstalledCli, "component", "add", "kind");
        Assert.True(File.Exists(kind));
        await mac.Ok(Path.Combine(mac.Bin, "kubectl"), "version", "--client");
        await mac.Ok(Path.Combine(mac.Bin, "helm"), "version", "--short");

        Assert.Equal(2, (await mac.Setup("--no-start", "--without", "linux-engine")).Exit);
    }
}
