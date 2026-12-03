namespace Dockyard.InstallTests;

[Collection(MachineCollection.Name)]
[Trait("Kind", "Install")]
[Trait("Component", "Hosts.Mac")]
public sealed class MacUninstallTests(MacInstalled mac) : IClassFixture<MacInstalled>
{
    [InstallFact(InstallOs.MacOS)]
    public async Task Uninstall_keeps_the_data_and_remove_data_takes_it()
    {
        await mac.Ok(mac.Cli, "uninstall");
        Assert.False(Directory.Exists(mac.App));
        Assert.False(Directory.Exists(mac.TrayApp));
        Assert.False(File.Exists(Path.Combine(mac.Home, "Library", "LaunchAgents", "com.byhofman.dockyard.plist")));
        Assert.True(File.Exists(Path.Combine(mac.Home, ".dockyard", "data.img")), "data kept");
        Assert.False(File.Exists(Path.Combine(mac.Home, ".docker", "run", "docker.sock")));
        var config = Path.Combine(mac.Home, ".docker", "config.json");
        Assert.False(File.Exists(config) && (await File.ReadAllTextAsync(config)).Contains("credsStore"), "no credential store left in the config");
        if (MacInstalled.Admin)
        {
            foreach (var path in new[] { "/usr/local/bin/dockyard", "/var/run/docker.sock", "/Library/LaunchDaemons/com.byhofman.dockyard.socket.plist", "/Library/LaunchDaemons/com.byhofman.dockyard.loopback.plist", "/etc/resolver/dockyard.internal" })
                Assert.False(File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null, path);
            Assert.NotEqual(0, (await Sh.Run("security", "find-certificate", "-c", "Dockyard Local CA", "/Library/Keychains/System.keychain")).Exit);
        }

        await mac.SetupOk("--no-start");
        Assert.True(File.Exists(Path.Combine(mac.MacOs, "Dockyard Dashboard")), "a fresh install gets the dashboard");
        await mac.Ok(mac.Cli, "uninstall", "--remove-data");
        Assert.False(Directory.Exists(Path.Combine(mac.Home, ".dockyard")), "data removed");
    }
}
