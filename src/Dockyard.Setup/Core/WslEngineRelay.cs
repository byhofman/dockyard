using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using Dockyard.Shared;
using Dockyard.Engine;

namespace Dockyard.Core;

// The Linux engine and its agent API as Windows programs reach them: named pipes that only this user can open, carried to
// dockyard-agent with the token it was given. A TCP port on Windows' loopback would be open to every user of the PC and
// to web pages through DNS rebinding, and the engine is root on what it mounts of C:.
// Message mode, as dockerd's own pipes have: docker's CloseWrite on a pipe is an empty message, which is passed on as a
// half-close (as the empty frame of UpstreamFrames), and docker exec and attach only get their output after it.
[SupportedOSPlatform("windows")]
// While the engine is stopped for being idle the names stay, and wake starts it again (null when it did, otherwise why not).
sealed class WslEngineRelay(IPAddress gate, string token, Func<bool>? asleep = null, Func<CancellationToken, Task<string?>>? wake = null) : IDisposable
{
    readonly CancellationTokenSource lifetime = new();
    AgentDialer agent = new(gate, token);

    // WSL's address can change when the engine starts again, and with it the agent.
    public IPAddress Gate
    {
        get => agent.Address;
        set => agent = new AgentDialer(value, token);
    }

    // False when another program already holds one of the names: whatever connects there would not reach this engine.
    public bool Start()
    {
        var pipes = new List<NamedPipeServerStream>();
        try
        {
            foreach (var name in new[] { EngineEndpoints.WslEnginePipe, EngineEndpoints.WslAgentPipe }) pipes.Add(Create(name, first: true));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            foreach (var pipe in pipes) pipe.Dispose();
            return false;
        }
        _ = Serve(pipes[0], EngineEndpoints.WslEnginePipe, "engine");
        _ = Serve(pipes[1], EngineEndpoints.WslAgentPipe, "api");
        return true;
    }

    static NamedPipeServerStream Create(string name, bool first) => new(name, PipeDirection.InOut,
        NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Message,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | (first ? PipeOptions.FirstPipeInstance : PipeOptions.None));

    Task Serve(NamedPipeServerStream first, string name, string service) =>
        AcceptLoop.Run(first, () => Create(name, first: false), (pipe, ct) => pipe.WaitForConnectionAsync(ct), pipe => _ = Relay(pipe, service), lifetime.Token);

    async Task Relay(NamedPipeServerStream pipe, string service)
    {
        using (pipe)
        {
            try
            {
                byte[]? first = null;
                if (asleep?.Invoke() == true)
                {
                    if (service != "engine" || wake is null) return;
                    first = await EngineWake.Admit(pipe, wake, lifetime.Token);
                    if (first is null)
                    {
                        pipe.WaitForPipeDrain();
                        return;
                    }
                }
                var (engine, framed) = await agent.Open(service, lifetime.Token);
                using (engine)
                {
                    if (first is not null) await TcpRelay.Send(engine, first, framed, lifetime.Token);
                    await TcpRelay.Carry(pipe, engine, framed, lifetime.Token);
                }
            }
            catch (Exception e) when (e is SocketException or IOException or ObjectDisposedException or OperationCanceledException) { }
        }
    }

    public bool EngineAnswers(int timeoutMs = 500) => Answers(Gate, EngineEndpoints.WslEnginePort, timeoutMs);

    public static bool Answers(IPAddress address, int port, int timeoutMs)
    {
        try
        {
            using var client = new TcpClient(address.AddressFamily);
            return client.ConnectAsync(address, port).Wait(timeoutMs) && client.Connected;
        }
        catch (AggregateException e) when (e.InnerException is SocketException) { return false; }
        catch (SocketException) { return false; }
    }

    public void Dispose() => lifetime.Cancel();
}
