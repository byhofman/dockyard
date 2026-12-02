using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;

namespace Dockyard.InstallTests;

[Collection(MachineCollection.Name)]
[Trait("Kind", "Install")]
[Trait("Component", "Hosts.Windows")]
public sealed class WindowsEngineTests(WindowsInstalled windows) : IClassFixture<WindowsInstalled>
{
    [InstallFact(InstallOs.Windows)]
    public async Task The_engine_runs_containers_and_keeps_a_volume_over_a_rerun()
    {
        await windows.StartLinuxEngine();
        await windows.LinuxOk("volume", "create", "dockyard-e2e");

        await windows.LinuxOk("run", "-d", "--name", "e2e-exec", "alpine:3.24", "sh", "-c", "echo exec-works > /marker; sleep 3600");
        try
        {
            Assert.Equal("exec-works", (await windows.LinuxOk("exec", "e2e-exec", "cat", "/marker")).Output);
            Assert.Equal("attached", (await windows.LinuxOk("run", "--rm", "alpine:3.24", "echo", "attached")).Output);
            var piped = await Sh.Run(windows.Docker, ["--context", "linux", "exec", "-i", "e2e-exec", "cat"], null, "through-stdin");
            Assert.Equal("through-stdin", piped.Output);
        }
        finally { await windows.Linux("rm", "-f", "e2e-exec"); }

        using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
            await Assert.ThrowsAnyAsync<Exception>(() => http.GetStringAsync("http://127.0.0.1:2375/_ping"));

        await windows.SetupOk("--no-start");
        await windows.StartLinuxEngine();
        await windows.LinuxOk("volume", "inspect", "dockyard-e2e");
    }

    [InstallFact(InstallOs.Windows)]
    public async Task host_docker_internal_reaches_a_service_on_Windows()
    {
        await windows.StartLinuxEngine();
        // WSL with NAT lets only the gateway past Windows' firewall; a CI runner has no mirrored networking and no one to
        // ask, so only there is the firewall turned off, for this test.
        var runner = Gate.Flag("GITHUB_ACTIONS");
        if (runner) await WindowsInstalled.Ps("Set-NetFirewallProfile -Profile Domain,Public,Private -Enabled False");
        using var listener = new HttpListener();
        listener.Prefixes.Add("http://+:18080/");
        try
        {
            listener.Start();
            var serving = Task.Run(async () =>
            {
                var context = await listener.GetContextAsync();
                await context.Response.OutputStream.WriteAsync("from-windows"u8.ToArray());
                context.Response.Close();
            });
            Assert.Equal("from-windows", await windows.InContainer("wget -qO- -T 20 http://host.docker.internal:18080/ 2>&1"));
            await serving;
        }
        finally
        {
            if (listener.IsListening) listener.Stop();
            if (runner) await WindowsInstalled.Ps("Set-NetFirewallProfile -Profile Domain,Public,Private -Enabled True");
        }
        Assert.Equal("refused", await windows.InContainer("wget -qO- -T 5 http://host.docker.internal:2375/version 2>/dev/null || echo refused"));
        Assert.Contains("Address", await windows.InContainer("nslookup dl-cdn.alpinelinux.org 2>&1"));
    }

    [InstallFact(InstallOs.Windows)]
    public async Task Container_domains_resolve_and_https_is_trusted_after_trust_https()
    {
        await windows.StartLinuxEngine();
        Assert.True(await WindowsInstalled.NamesRouted(), "windows sends the name space to Dockyard");
        await windows.LinuxOk("run", "-d", "--name", "e2e-web", "nginx:alpine");
        try
        {
            using var tray = Process.Start(windows.Tray)!;
            await Sh.Until(async () => (await WindowsInstalled.Ps("(Resolve-DnsName e2e-web.dockyard.internal -Type A -ErrorAction SilentlyContinue).IPAddress")).Contains("127.77.0.1"), "the name to resolve", 60);
            Assert.Equal("200", (await windows.Ok("curl.exe", "-s", "-o", "NUL", "-w", "%{http_code}", "--max-time", "15", "http://e2e-web.dockyard.internal/")).Output);
            await WindowsInstalled.StopTray();

            await windows.SetupOk("--no-start", "--trust-https");
            var ca = WindowsInstalled.TrustedCa();
            Assert.NotNull(ca);
            Assert.Contains(ca.Extensions, e => e.Oid?.Value == "2.5.29.30" && e.Critical);
            using var again = Process.Start(windows.Tray)!;
            await Task.Delay(15000);
            // --ssl-no-revoke: this curl asks Windows to check revocation and fails when a private CA publishes no such list.
            Assert.Equal("200", (await windows.Ok("curl.exe", "-s", "--ssl-no-revoke", "-o", "NUL", "-w", "%{http_code}", "--max-time", "15", "https://e2e-web.dockyard.internal/")).Output);
            await WindowsInstalled.StopTray();

            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dockyard", "ca");
            Assert.False(File.Exists(Path.Combine(folder, "ca.key")), "no plain key on disk, C: being visible from WSL");
            Assert.DoesNotContain("PRIVATE KEY", System.Text.Encoding.ASCII.GetString(await File.ReadAllBytesAsync(Path.Combine(folder, "ca.key.dpapi"))));
        }
        finally
        {
            await WindowsInstalled.StopTray();
            await windows.Linux("rm", "-f", "e2e-web");
        }
    }

    [InstallFact(InstallOs.Windows)]
    public async Task A_kind_cluster_is_created_reachable_from_Windows_and_deleted()
    {
        await windows.StartLinuxEngine();
        // As a new terminal has it: the Docker folder on the PATH, and kind following the docker context.
        var env = new Dictionary<string, string?> { ["DOCKER_CONTEXT"] = "linux", ["PATH"] = Path.GetDirectoryName(windows.Docker) + ";" + Environment.GetEnvironmentVariable("PATH") };
        var created = await Sh.Run(windows.Kind, ["create", "cluster", "--name", "e2e", "--wait", "180s"], env);
        try
        {
            Assert.True(created.Exit == 0, created.ToString());
            Assert.Contains("e2e", (await Sh.Run(windows.Kind, ["get", "clusters"], env)).Output);
            var kubeconfig = (await Sh.Run(windows.Kind, ["get", "kubeconfig", "--name", "e2e"], env)).Output;
            var server = Regex.Match(kubeconfig, @"server: (\S+)").Groups[1].Value;
            Assert.StartsWith("https://127.0.0.1:", server);
            using var http = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true }) { Timeout = TimeSpan.FromSeconds(15) };
            Assert.Equal("ok", await http.GetStringAsync($"{server}/livez"));
        }
        finally { await Sh.Run(windows.Kind, ["delete", "cluster", "--name", "e2e"], env); }
        Assert.Equal("", (await windows.LinuxOk("ps", "-aq", "--filter", "label=io.x-k8s.kind.cluster=e2e")).Output);
    }
}
