using System.Text;
using System.Text.Json;
using Dockyard.Engine.Transport;

namespace Dockyard.Engine;

// The part of Dockyard that lives next to the engine. Not every engine has one: the Windows engine does not,
// and neither does whatever else a docker context may point at.
public sealed class AgentClient(DockerEndpoint endpoint) : IClusterAgent
{
    internal DockerEndpoint Endpoint => endpoint;

    public static AgentClient? For(DockerEndpoint engine)
    {
        if (engine.Kind == EndpointKind.NamedPipe && engine.Address == EngineEndpoints.WslEnginePipe)
            return new AgentClient(DockerEndpoint.Parse(EngineEndpoints.WslAgentHost));
        if (engine.Kind != EndpointKind.Unix) return null;
        if (engine.Address is EngineEndpoints.EngineSocket or EngineEndpoints.EngineSocketRun)
            return new AgentClient(DockerEndpoint.Parse("unix://" + EngineEndpoints.AgentSocket));
        if (engine.Address.EndsWith("/.dockyard/" + EngineEndpoints.MacEngineSocketName, StringComparison.Ordinal))
            return new AgentClient(DockerEndpoint.Parse("unix://" + EngineEndpoints.MacAgentSocket(engine.Address)));
        return null;
    }

    async Task<AgentReply> Ask(AgentRequest request, CancellationToken ct)
    {
        await using var stream = await Connect(ct);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        using var reader = new StreamReader(stream, leaveOpen: true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(request, AgentClientJson.Default.AgentRequest));
        var line = await reader.ReadLineAsync(ct) ?? throw new IOException("The agent closed the connection");
        var reply = JsonSerializer.Deserialize(line, AgentClientJson.Default.AgentReply) ?? throw new IOException("The agent sent nothing usable");
        return reply.Error is { } error ? throw new InvalidOperationException(error) : reply;
    }

    // A pipe nobody serves, as when no tray runs on Windows, times out instead of refusing; callers treat both alike.
    async Task<Stream> Connect(CancellationToken ct)
    {
        try { return await DockerTransport.Connect(endpoint, ct); }
        catch (TimeoutException e) { throw new IOException("The agent next to the engine did not answer", e); }
    }

    static DomainList List(AgentReply reply) => new(reply.Domains ?? [], reply.Https);

    public async Task<DomainList> DomainsAsync(CancellationToken ct = default) =>
        List(await Ask(new AgentRequest { Op = AgentOps.Domains }, ct));

    public async Task<DomainList> ChoosePortAsync(string container, int? port, CancellationToken ct = default) =>
        List(await Ask(new AgentRequest { Op = AgentOps.ChoosePort, Container = container, Port = port }, ct));

    public Task SetCertificateAsync(string certPem, string keyPem, CancellationToken ct = default) =>
        Ask(new AgentRequest { Op = AgentOps.Tls, Cert = certPem, Key = keyPem }, ct);

    // Container domains on or off: names under dockyard.internal, the proxy and what clusters publish.
    public Task SetNamesAsync(bool on, CancellationToken ct = default) =>
        Ask(new AgentRequest { Op = AgentOps.Names, On = on }, ct);

    // The engine's memory is freed once it has been idle for freeAfter (null: never). Returns how long it has been idle,
    // or null while it is in use.
    public async Task<TimeSpan?> IdleAsync(TimeSpan? freeAfter, CancellationToken ct = default) =>
        (await Ask(new AgentRequest { Op = AgentOps.Idle, FreeAfter = (int)(freeAfter?.TotalSeconds ?? 0) }, ct)).IdleSeconds is { } seconds
            ? TimeSpan.FromSeconds(seconds) : null;

    public async Task<HostNames> HostNamesAsync(CancellationToken ct = default)
    {
        var reply = await Ask(new AgentRequest { Op = AgentOps.HostNames }, ct);
        return new HostNames(reply.Zones ?? [], reply.Records ?? []);
    }

    // Declared domains: zones besides dockyard.internal that clusters publish to and the agent answers for.
    public Task SetZonesAsync(IReadOnlyList<string> zones, CancellationToken ct = default) =>
        Ask(new AgentRequest { Op = AgentOps.Zones, Zones = [.. zones] }, ct);

    public Task SetClusterWantsAsync(IReadOnlyList<ClusterWant> wants, CancellationToken ct = default) =>
        Ask(new AgentRequest { Op = AgentOps.ClusterWants, Wants = [.. wants] }, ct);

    public async Task<ClusterServicesStatus> ClusterStatusAsync(CancellationToken ct = default)
    {
        var reply = await Ask(new AgentRequest { Op = AgentOps.ClusterStatus }, ct);
        return new ClusterServicesStatus(reply.Clusters ?? [], reply.ClusterErrors ?? []);
    }
}
