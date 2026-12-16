using System.Net.Sockets;
using Dockyard.Engine;

namespace Dockyard.Agent;

// The VM's agent: the docker proxy, port forwards, control channel and API on vsock, and the watchers that report to the Mac.
sealed class Agent
{
    readonly ITransport transport;
    readonly Action<string> log;
    readonly AgentApi? api;
    readonly ResourceSaver? saver;
    readonly ControlChannel control;
    readonly PortWatcher ports;

    public Agent(ITransport transport, Action<string> log, AgentApi? api = null, ResourceSaver? saver = null)
    {
        this.transport = transport;
        this.log = log;
        this.api = api;
        this.saver = saver;
        ports = new PortWatcher(log, message => control!.Send(message));
        control = new ControlChannel(log, () => ports.Current, saver, ns => GuestSystem.SetClock(ns, log), () => GuestSystem.PowerOff(log));
    }

    public async Task Run(CancellationToken ct)
    {
        await Task.WhenAll(
            Serve(VsockPorts.Docker, (client, token) => DockerProxy.Serve(client, EngineEndpoints.EngineSocket, token, MacSocket.ToEngine, saver), ct),
            Serve(VsockPorts.Forward, Forwarder.Serve, ct),
            Serve(VsockPorts.Control, control.Serve, ct),
            Serve(VsockPorts.Api, (client, token) => api is null ? Task.CompletedTask : api.Handle(client.Stream, token), ct),
            ports.Watch(ct),
            ports.WatchHostNetwork(ct),
            MemoryReport.Run(control.Send, saver, MemoryReport.MemInfo, ct),
            DiskTrim.Run(log, ct));
    }

    async Task Serve(int port, Func<IConnection, CancellationToken, Task> handle, CancellationToken ct)
    {
        IListener listener;
        try
        {
            listener = transport.Listen(port);
        }
        catch (SocketException e)
        {
            log($"cannot listen on {port}: {e.Message}");
            throw;
        }
        using var owned = listener;
        log($"listening on {port}");
        while (!ct.IsCancellationRequested)
        {
            var client = await listener.AcceptAsync(ct);
            _ = Task.Run(async () =>
            {
                using var connection = client;
                try { await handle(connection, ct); }
                catch (Exception e) when (e is IOException or SocketException or OperationCanceledException) { }
                catch (Exception e) { log($"port {port}: {e.Message}"); }
            }, ct);
        }
    }
}
