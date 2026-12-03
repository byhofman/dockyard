using System.Net;
using System.Net.Sockets;
using System.Text;
using Dockyard.Engine;

namespace Dockyard.Core;

// One connection to the WSL agent for dockyard-host, with the token and the service: framed (UpstreamFrames) unless the
// agent closes on that header, as one from before frames does. An app update leaves a running engine with its agent until
// the engine starts again, and each start gets a new dialer.
sealed class AgentDialer(IPAddress address, string token, int port = EngineEndpoints.WslEnginePort)
{
    volatile bool withoutFrames;

    public IPAddress Address => address;

    public async Task<(Socket Engine, bool Framed)> Open(string service, CancellationToken ct)
    {
        if (!withoutFrames)
        {
            var engine = await Dial($"{token} {service} {UpstreamFrames.Mark}\n", ct);
            var answer = new byte[1];
            try
            {
                if (await engine.ReceiveAsync(answer, ct) == 1 && answer[0] == UpstreamFrames.Accepted) return (engine, true);
            }
            catch
            {
                engine.Dispose();
                throw;
            }
            engine.Dispose();
            withoutFrames = true;
        }
        return (await Dial($"{token} {service}\n", ct), false);
    }

    async Task<Socket> Dial(string header, CancellationToken ct)
    {
        var engine = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await engine.ConnectAsync(address, port, ct);
            await engine.SendAsync(Encoding.ASCII.GetBytes(header), ct);
            return engine;
        }
        catch
        {
            engine.Dispose();
            throw;
        }
    }
}
