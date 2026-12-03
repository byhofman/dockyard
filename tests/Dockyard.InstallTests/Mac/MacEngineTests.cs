using System.Text.RegularExpressions;

namespace Dockyard.InstallTests;

[Collection(MachineCollection.Name)]
[Trait("Kind", "Install")]
[Trait("Component", "Hosts.Mac")]
public sealed class MacEngineTests(MacInstalled mac) : IClassFixture<MacInstalled>
{
    // Needs a Mac that can run a VM: Apple-silicon CI runners have no nested virtualization.
    [InstallFact(InstallOs.MacOS)]
    public async Task The_engine_boots_keeps_a_volume_and_runs_a_kind_cluster()
    {
        Assert.SkipUnless(Gate.Flag("DOCKYARD_INSTALL_BOOT"), "Set DOCKYARD_INSTALL_BOOT=1 on a Mac that can boot the VM");
        var config = Path.Combine(mac.Home, ".dockyard", "vm.json");
        await File.WriteAllTextAsync(config, Regex.Replace(await File.ReadAllTextAsync(config), @"(""memoryMiB""\s*:\s*)\d+", "${1}2048"));
        await mac.StartEngine();
        await mac.Ok(mac.Docker, "volume", "create", "dockyard-e2e");
        var env = new Dictionary<string, string?>(mac.ChildEnv) { ["PATH"] = mac.Bin + ":" + mac.ChildEnv["PATH"] };
        var created = await Sh.Run(Path.Combine(mac.Bin, "kind"), ["create", "cluster", "--name", "e2e", "--wait", "180s"], env);
        try { Assert.True(created.Exit == 0, created.ToString()); }
        finally { await Sh.Run(Path.Combine(mac.Bin, "kind"), ["delete", "cluster", "--name", "e2e"], env); }
        Assert.Equal("", (await mac.Ok(mac.Docker, "ps", "-aq", "--filter", "label=io.x-k8s.kind.cluster=e2e")).Output);
        await mac.StopEngine();

        await mac.StartEngine();
        await mac.Ok(mac.Docker, "volume", "inspect", "dockyard-e2e");
        await mac.StopEngine();
    }

    [InstallFact(InstallOs.MacOS)]
    public async Task Container_domains_are_routed_and_the_CA_is_trusted_and_name_constrained()
    {
        Assert.SkipUnless(MacInstalled.Admin, "Set DOCKYARD_INSTALL_ADMIN=1 to let setup change system files");
        Assert.Contains("port 15353", await File.ReadAllTextAsync("/etc/resolver/dockyard.internal"));
        Assert.Contains("inet 127.77.0.1 ", (await Sh.Ok("ifconfig", "lo0")).Output);
        // Dockyard uses the login keychain by its path, so this home needs one; made here and unlocked, as a login does.
        var keychain = Path.Combine(mac.Home, "Library", "Keychains", "login.keychain-db");
        Directory.CreateDirectory(Path.GetDirectoryName(keychain)!);
        await Sh.Ok("security", "create-keychain", "-p", "e2e", keychain);
        await Sh.Ok("security", "unlock-keychain", "-p", "e2e", keychain);
        await Sh.Ok("security", "set-keychain-settings", keychain);
        await mac.SetupOk("--no-start", "--without", "dashboard", "--trust-https");

        var ca = Path.Combine(mac.Home, ".dockyard", "ca");
        Assert.True(File.Exists(Path.Combine(ca, "ca.pem")));
        Assert.False(File.Exists(Path.Combine(ca, "ca.key")), "no file holds the key, /Users being shared with the engine");
        await Sh.Ok("security", "find-generic-password", "-s", "Dockyard Local CA key", keychain);
        await Sh.Ok("security", "find-certificate", "-c", "Dockyard Local CA", "/Library/Keychains/System.keychain");
        var text = (await Sh.Ok("openssl", "x509", "-in", Path.Combine(ca, "ca.pem"), "-noout", "-text")).Output;
        Assert.Matches(@"Name Constraints: critical[\s\S]{0,200}DNS:dockyard\.internal", text);
    }
}
