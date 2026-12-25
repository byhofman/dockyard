using System.Net;
using System.Net.Sockets;
using System.Text;
using Dockyard.Engine;

namespace Dockyard.Core;

// One connection to the WSL agent for dockyard-host, with the token, the service and the mark for UpstreamFrames.
sealed class AgentDialer(IPAddress address, string token, int port = EngineEndpoints.WslEnginePort)
{
    public IPAddress Address => address;

    public async Task<Socket> Open(string service, CancellationToken ct)
    {
        var engine = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await engine.ConnectAsync(address, port, ct);
            await engine.SendAsync(Encoding.ASCII.GetBytes($"{token} {service} {UpstreamFrames.Mark}\n"), ct);
            var answer = new byte[1];
            if (await engine.ReceiveAsync(answer, ct) == 1 && answer[0] == UpstreamFrames.Accepted) return engine;
            throw new IOException("The engine's agent did not take the connection");
        }
        catch
        {
            engine.Dispose();
            throw;
        }
    }
}
