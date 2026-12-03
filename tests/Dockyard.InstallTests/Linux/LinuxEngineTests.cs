using System.Net;
using System.Text.RegularExpressions;

namespace Dockyard.InstallTests;

[Collection(MachineCollection.Name)]
[Trait("Kind", "Install")]
[Trait("Component", "Hosts.Linux")]
public sealed class LinuxEngineTests(LinuxInstalled linux) : IClassFixture<LinuxInstalled>
{
    [InstallFact(InstallOs.Linux)]
    public async Task host_docker_internal_reaches_a_service_on_this_machines_loopback()
    {
        await LinuxInstalled.DockerOk("version");
        await Task.Delay(2000);
        Assert.Equal(0, (await LinuxInstalled.Sudo("systemctl", "is-active", "--quiet", "dockyard-host.service")).Exit);
        await LinuxInstalled.SudoOk("iptables", "-S", "DOCKYARD-INPUT");
        Assert.Contains("198.19.250.1", (await Sh.Ok("ip", "addr", "show", "lo")).Output);

        using var listener = new HttpListener();
        listener.Prefixes.Add("http://127.0.0.1:18081/");
        listener.Start();
        var serving = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext context;
                try { context = await listener.GetContextAsync(); } catch (Exception) { return; }
                await context.Response.OutputStream.WriteAsync("from-the-host"u8.ToArray());
                context.Response.Close();
            }
        });
        try
        {
            foreach (var network in new[] { new string[0], new[] { "--network", "host" } })
            {
                var reply = await LinuxInstalled.DockerOk(["run", "--rm", .. network, "alpine:3.24", "wget", "-qO-", "-T", "15", "http://host.docker.internal:18081/"]);
                Assert.Equal("from-the-host", reply.Output);
            }
        }
        finally { listener.Stop(); await serving; }
        await LinuxInstalled.DockerOk("run", "--rm", "alpine:3.24", "nslookup", "dl-cdn.alpinelinux.org");
    }

    [InstallFact(InstallOs.Linux)]
    public async Task Container_domains_resolve_and_https_is_trusted_after_trust_https()
    {
        await LinuxInstalled.DockerOk("run", "-d", "--name", "e2e-web", "nginx:alpine");
        try
        {
            foreach (var service in new[] { "dockyard-dns", "dockyard-proxy", "dockyard-etcd" })
                await Sh.Until(async () => (await LinuxInstalled.Docker("inspect", "-f", "{{.State.Running}} {{index .Config.Labels \"dockyard.service\"}}", service)).Output == $"true {service["dockyard-".Length..]}", $"{service} to run", 60);
            Assert.Contains("127.77.0.1", (await Sh.Ok("resolvectl", "query", "e2e-web.dockyard.internal")).Output);
            await Sh.Until(async () => await LinuxInstalled.Http("http://e2e-web.dockyard.internal/", 5) == "200", "http to reach the name", 30);
            Assert.DoesNotContain(":80 ", string.Join('\n', (await Sh.Ok("ss", "-ltn")).Output.Split('\n').Where(l => !Regex.IsMatch(l, @"127\.0\.0\.5[34]"))));
            Assert.Equal("000", await LinuxInstalled.Http("https://e2e-web.dockyard.internal/", 5));

            await linux.SetupOk("--no-start", "--trust-https");
            // Setup restarted the agent and the resolver, and the agent looks containers up again when it starts.
            await Sh.Until(async () => await LinuxInstalled.Http("https://e2e-web.dockyard.internal/", 5) == "200", "https to be trusted", 40);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(LinuxInstalled.CaFolder, "ca.key")));
            var text = (await Sh.Ok("openssl", "x509", "-in", Path.Combine(LinuxInstalled.CaFolder, "ca.pem"), "-noout", "-text")).Output;
            Assert.Matches(@"Name Constraints: critical[\s\S]{0,200}DNS:dockyard\.internal", text);
        }
        finally { await LinuxInstalled.Docker("rm", "-f", "e2e-web"); }
    }

    [InstallFact(InstallOs.Linux)]
    public async Task A_kind_cluster_is_created_reachable_and_deleted_and_kind_comes_back()
    {
        Assert.True(File.Exists("/usr/local/bin/kind"));
        Assert.True(File.Exists("/etc/dockyard/kind"), "marked as Dockyard's");
        await Sh.Ok("kubectl", "version", "--client");
        await Sh.Ok("helm", "version", "--short");
        var created = await Sh.Run("kind", "create", "cluster", "--name", "e2e", "--wait", "180s");
        try
        {
            Assert.True(created.Exit == 0, created.ToString());
            Assert.Contains("e2e", (await Sh.Ok("kind", "get", "clusters")).Output);
            var server = Regex.Match((await Sh.Ok("kind", "get", "kubeconfig", "--name", "e2e")).Output, @"server: (\S+)").Groups[1].Value;
            Assert.StartsWith("https://127.0.0.1:", server);
            Assert.Equal("ok", (await Sh.Ok("curl", "-sk", "--max-time", "10", $"{server}/livez")).Output);
        }
        finally { await Sh.Run("kind", "delete", "cluster", "--name", "e2e"); }
        Assert.Equal("", (await LinuxInstalled.DockerOk("ps", "-aq", "--filter", "label=io.x-k8s.kind.cluster=e2e")).Output);

        await linux.SetupOk("--no-start", "--without", "kind");
        Assert.False(File.Exists("/usr/local/bin/kind"), "kind is gone");
        await linux.SetupOk("--no-start");
        Assert.False(File.Exists("/usr/local/bin/kind"), "it stays gone on a rerun");
        await linux.SetupOk("--no-start", "--with", "kind");
        Assert.True(File.Exists("/etc/dockyard/kind"));
    }
}
