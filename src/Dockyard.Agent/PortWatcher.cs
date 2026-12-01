using Dockyard.Engine;
using Dockyard.Engine.Transport;

namespace Dockyard.Agent;

// The ports the Mac forwards: what running containers publish, and what --network host containers listen on.
sealed class PortWatcher(Action<string> log, Action<ControlMessage> send)
{
    static readonly TimeSpan HostNetworkInterval = TimeSpan.FromSeconds(2);
    static readonly IReadOnlySet<int> OwnPorts = new HashSet<int> { GuestAddresses.HostProxyPort, GuestAddresses.DomainHttpPort, GuestAddresses.DomainHttpsPort, 53 };

    readonly object portsLock = new();
    List<PublishedPort> ports = [];
    List<PublishedPort> published = [];
    volatile bool hasHostNetwork;

    public List<PublishedPort> Current
    {
        get { lock (portsLock) return ports; }
    }

    public async Task Watch(CancellationToken ct)
    {
        using var docker = new DockerClient(DockerEndpoint.Parse(EngineEndpoints.EngineSocketUri));
        var failures = new FailureStretch(log, "ports: watching containers");
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var since = DateTimeOffset.UtcNow.AddSeconds(-1);
                await Refresh(docker, ct);
                failures.Recovered();
                await foreach (var e in docker.EventsAsync(["container"], since, ct))
                    if (e.Action is "start" or "die" or "destroy" or "pause" or "unpause") await Refresh(docker, ct);
            }
            catch (Exception e)
            {
                ct.ThrowIfCancellationRequested();
                failures.Failed(e);
                await Task.Delay(1000, ct);
            }
        }
    }

    async Task Refresh(DockerClient docker, CancellationToken ct) => Update(await docker.ListContainersAsync(all: false, ct), ReadIfThere);

    internal void Update(IReadOnlyList<ContainerSummary> containers, Func<string, string?> readFile)
    {
        published = PublishedPorts.From(containers);
        hasHostNetwork = containers.Any(c => c.State == "running" && c.HostConfig?.NetworkMode == "host");
        Report(readFile);
    }

    void Report(Func<string, string?> readFile)
    {
        var next = ListeningPorts.Merge(published, hasHostNetwork ? ListeningPorts.Read(readFile, OwnPorts) : []);
        lock (portsLock)
        {
            if (next.SequenceEqual(ports)) return;
            ports = next;
        }
        log("ports: " + string.Join(", ", next.Select(p => $"{p.Protocol}/{p.Port}")));
        send(new ControlMessage { Type = ControlTypes.Ports, Ports = next });
    }

    static string? ReadIfThere(string file)
    {
        try { return File.ReadAllText(file); }
        catch (IOException) { return null; }
    }

    // A server in a --network host container can start any time after its container did, and only the kernel knows.
    // Nothing is polled unless such a container runs.
    public async Task WatchHostNetwork(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(HostNetworkInterval, ct);
            if (hasHostNetwork) Report(ReadIfThere);
        }
    }
}
