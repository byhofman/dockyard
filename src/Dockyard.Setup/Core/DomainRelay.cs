using System.Net;
using System.Net.Sockets;
using Dockyard.Engine;

namespace Dockyard.Core;

// On Windows only loopback is shared with WSL, also in mirrored networking, and a container's address is not reachable
// at all. So a name resolves to an address of Dockyard's own on Windows' loopback, and this passes on what arrives there
// as it is: HTTPS is ended by the agent's proxy, with its certificate, never here. Nothing on 127.0.0.1:80 can clash with
// it, such as another Docker app's published port. Names are DomainResolver's.
sealed class DomainRelay(Action<string> log) : IDisposable
{
    public static readonly IPAddress Address = GuestAddresses.HostLoopback;
    public static readonly IReadOnlyList<(int Port, int Target)> Ports = GuestAddresses.HostLoopbackRelays;

    readonly List<Socket> sockets = [];
    readonly CancellationTokenSource lifetime = new();

    public IReadOnlyList<IPEndPoint> Listening => [.. sockets.Select(s => (IPEndPoint)s.LocalEndPoint!)];

    public void Start() => Start(Address, Ports, IPAddress.Loopback);

    public void Start(IPAddress address, IReadOnlyList<(int Port, int Target)> ports, IPAddress target)
    {
        foreach (var (port, to) in ports)
        {
            var listener = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                listener.Bind(new IPEndPoint(address, port));
                listener.Listen(128);
                sockets.Add(listener);
                _ = Accept(listener, target, to);
            }
            catch (SocketException e)
            {
                listener.Dispose();
                log($"Container domains: {address}:{port} is not available ({e.SocketErrorCode})");
            }
        }
    }

    async Task Accept(Socket listener, IPAddress target, int port)
    {
        try
        {
            while (true)
            {
                var client = await listener.AcceptAsync(lifetime.Token);
                _ = TcpRelay.Forward(client, target, port);
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException) { }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        foreach (var socket in sockets) socket.Dispose();
    }
}
