using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Dockyard.Engine;
using Dockyard.Engine.Transport;

namespace Dockyard.Agent.Tests;

// The apps' AgentClient against the agent's AgentApi over a real socket: every call the client makes is one the agent
// knows, with the fields it reads.
[Trait("Kind", "Integration")]
[Trait("Component", "Agent.Wire")]
public sealed class AgentWireTests : IAsyncDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("dockyard-wire-").FullName;
    readonly CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    readonly List<Task> serving = [];

    public async ValueTask DisposeAsync()
    {
        cts.Cancel();
        Task[] running;
        lock (serving) running = [.. serving];
        await Task.WhenAll(running);
        lock (serving) running = [.. serving];
        await Task.WhenAll(running);
        Directory.Delete(dir, recursive: true);
        cts.Dispose();
    }

    [Fact]
    public async Task Every_call_of_the_apps_client_is_answered_by_the_agent()
    {
        var table = new DomainTable(() => throw new InvalidOperationException("no engine here"), Path.Combine(dir, "domain-ports.json"), _ => { });
        var clusters = new ClusterServices(new NoClusters(), Path.Combine(dir, "cluster-wants.json"), _ => { });
        var saver = new ResourceSaver(() => DateTime.UtcNow, _ => Task.FromResult(true), () => Task.CompletedTask, _ => { });
        var api = new AgentApi(table, new DomainProxy(table, _ => { }), clusters: clusters, saver: saver);
        var client = new AgentClient(DockerEndpoint.Parse("unix://" + Serve(api)));
        using var key = RSA.Create(2048);
        var cert = new CertificateRequest("CN=test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.Now, DateTimeOffset.Now.AddDays(1));
        var ct = TestContext.Current.CancellationToken;

        Assert.False((await client.DomainsAsync(ct)).Https);
        await client.SetCertificateAsync(cert.ExportCertificatePem(), key.ExportPkcs8PrivateKeyPem(), ct);
        Assert.True((await client.ChoosePortAsync("web", 8080, ct)).Https);
        await client.SetNamesAsync(true, ct);
        await client.SetZonesAsync(["example.test"], ct);
        Assert.Contains("example.test", (await client.HostNamesAsync(ct)).Zones);
        await client.SetClusterWantsAsync([new ClusterWant("dev", true, [80], false)], ct);
        Assert.Empty((await client.ClusterStatusAsync(ct)).Errors);
        await client.IdleAsync(TimeSpan.FromMinutes(5), ct);
        Assert.Equal(TimeSpan.FromMinutes(5), saver.FreeAfter);
    }

    [Fact]
    public void The_agents_op_names_stay_as_they_are_on_the_wire()
    {
        Assert.Equal(
            ["domains", "choose-port", "names", "zones", "tls", "host-names", "cluster-wants", "cluster-status", "idle"],
            [AgentOps.Domains, AgentOps.ChoosePort, AgentOps.Names, AgentOps.Zones, AgentOps.Tls, AgentOps.HostNames, AgentOps.ClusterWants, AgentOps.ClusterStatus, AgentOps.Idle]);
        Assert.Equal(["ports", "memory", "clock", "saver", "stop"], [ControlTypes.Ports, ControlTypes.Memory, ControlTypes.Clock, ControlTypes.Saver, ControlTypes.Stop]);
    }

    string Serve(AgentApi api)
    {
        var path = Path.Combine(dir, "agent.sock");
        var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen(4);
        lock (serving) serving.Add(Task.Run(async () =>
        {
            using (listener)
                try
                {
                    while (true)
                    {
                        var socket = await listener.AcceptAsync(cts.Token);
                        lock (serving) serving.Add(Task.Run(async () =>
                        {
                            await using var stream = new NetworkStream(socket, ownsSocket: true);
                            try { await api.Handle(stream, cts.Token); } catch (Exception e) when (e is IOException or OperationCanceledException) { }
                        }));
                    }
                }
                catch (OperationCanceledException) { }
        }));
        return path;
    }

    sealed class NoClusters : IClusterEngine
    {
        public Task<IReadOnlyList<ContainerSummary>> List(CancellationToken ct) => Task.FromResult<IReadOnlyList<ContainerSummary>>([]);
        public Task Run(ServiceContainerSpec spec, CancellationToken ct) => Task.CompletedTask;
        public Task Start(string id, CancellationToken ct) => Task.CompletedTask;
        public Task Remove(string id, CancellationToken ct) => Task.CompletedTask;
        public Task Connect(string network, string id, CancellationToken ct) => Task.CompletedTask;
    }
}
