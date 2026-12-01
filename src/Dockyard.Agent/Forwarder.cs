using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Dockyard.Agent;

// A connection from the Mac for a published port: its forward header, then the stream or the framed datagrams.
static class Forwarder
{
    public static async Task Serve(IConnection client, CancellationToken ct)
    {
        var line = await ReadLine(client.Stream, ct);
        if (line is null || ForwardHeader.Parse(line) is not { } header) return;

        if (header.Protocol == ForwardProtocol.Tcp)
        {
            using var target = await ConnectTcp(header.Port, ct);
            await Pump.Both(client, target, ct);
            return;
        }

        using var udp = new UdpClient();
        udp.Connect(IPAddress.Loopback, header.Port);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var replies = Task.Run(async () =>
        {
            while (!linked.IsCancellationRequested)
            {
                var result = await udp.ReceiveAsync(linked.Token);
                await client.Stream.WriteAsync(UdpFrame.Encode(result.Buffer), linked.Token);
            }
        }, linked.Token);
        while (await UdpFrame.ReadAsync(client.Stream, ct) is { } datagram) await udp.SendAsync(datagram, ct);
        await linked.CancelAsync();
        try { await replies; } catch (Exception) { }
    }

    // A server in a --network host container may listen on IPv6 only.
    static async Task<SocketConnection> ConnectTcp(int port, CancellationToken ct)
    {
        try { return await ConnectTcp(IPAddress.Loopback, port, ct); }
        catch (SocketException) { return await ConnectTcp(IPAddress.IPv6Loopback, port, ct); }
    }

    static async Task<SocketConnection> ConnectTcp(IPAddress address, int port, CancellationToken ct)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(address, port, ct);
            return new SocketConnection(socket);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    // The header is read byte by byte so no payload bytes are buffered away from the pump.
    static async Task<string?> ReadLine(Stream stream, CancellationToken ct)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (bytes.Count < 64)
        {
            if (await stream.ReadAsync(one, ct) == 0) return null;
            if (one[0] == '\n') return Encoding.ASCII.GetString(bytes.ToArray());
            bytes.Add(one[0]);
        }
        return null;
    }
}
