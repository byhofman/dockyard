namespace Dockyard.InstallTests;

[Collection(MachineCollection.Name)]
[Trait("Kind", "Install")]
[Trait("Component", "Hosts.Linux")]
public sealed class LinuxUninstallTests(LinuxInstalled linux) : IClassFixture<LinuxInstalled>
{
    [InstallFact(InstallOs.Linux)]
    public async Task Uninstall_leaves_nothing_but_docker_and_its_data_and_a_fresh_install_finds_it()
    {
        await LinuxInstalled.DockerOk("volume", "create", "dockyard-e2e");
        await linux.Ok("sudo", linux.Cli, "uninstall");
        Assert.False(File.Exists($"{LinuxInstalled.TrayDir}/dockyard-tray"));
        Assert.False(File.Exists($"{LinuxInstalled.AppDir}/dockyard-cli"));
        Assert.False(File.Exists(LinuxInstalled.Marker), "setup undone");
        foreach (var path in new[]
        {
            "/etc/systemd/system/dockyard-host.service", "/usr/local/bin/kind", "/usr/local/share/ca-certificates/dockyard-local-ca.crt",
            Path.Combine(LinuxInstalled.CaFolder, "ca.key"), "/etc/systemd/resolved.conf.d/dockyard.conf",
        })
            Assert.False(File.Exists(path), path);
        Assert.NotEqual(0, (await Sh.Run("sh", "-c", "grep -rl 'Dockyard Local CA' /etc/ssl/certs")).Exit);
        Assert.DoesNotContain("198.19.250.", (await Sh.Ok("ip", "addr", "show", "lo")).Output);
        var daemon = "/etc/docker/daemon.json";
        Assert.False(File.Exists(daemon) && (await File.ReadAllTextAsync(daemon)).Contains("198.19.250.1"), "daemon.json no longer names the agent");
        var rules = (await LinuxInstalled.SudoOk("sh", "-c", "iptables -S; iptables -t nat -S")).Output;
        Assert.DoesNotMatch(@"198\.19\.250\.|127\.77\.0\.1|DOCKYARD-INPUT", rules);

        await LinuxInstalled.Sudo("systemctl", "reset-failed", "docker.socket", "docker.service");
        await LinuxInstalled.SudoOk("systemctl", "restart", "docker.socket", "docker.service");
        await LinuxInstalled.DockerOk("volume", "inspect", "dockyard-e2e");
        await LinuxInstalled.DockerOk("volume", "rm", "dockyard-e2e");

        await linux.SetupOk("--no-start");
        Assert.True(File.Exists($"{LinuxInstalled.DashboardDir}/dockyard-dashboard"), "a fresh install gets the dashboard");
        Assert.Contains("198.19.250.1", await File.ReadAllTextAsync(daemon));
    }
}
