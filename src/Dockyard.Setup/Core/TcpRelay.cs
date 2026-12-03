using System.Net;
using System.Net.Sockets;
using Dockyard.Engine;

namespace Dockyard.Core;

static class TcpRelay
{
    public static async Task Forward(Socket client, IPAddress address, int port)
    {
        using (client)
        using (var target = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp))
        {
            try
            {
                await target.ConnectAsync(address, port);
                await Task.WhenAll(Copy(client, target), Copy(target, client));
            }
            catch (Exception e) when (e is SocketException or IOException or ObjectDisposedException) { }
        }
    }

    // A client done sending is passed on as the empty frame when framed, otherwise as a half-close, and what the engine
    // still sends reaches it until the engine ends. Disposing both afterwards is the caller's, which also ends the
    // client's direction.
    public static async Task Carry(Stream client, Socket engine, bool framed, CancellationToken ct)
    {
        var sending = Send();
        var buffer = new byte[16 * 1024];
        int n;
        while ((n = await engine.ReceiveAsync(buffer, ct)) > 0)
        {
            await client.WriteAsync(buffer.AsMemory(0, n), ct);
            await client.FlushAsync(ct);
        }
        if (sending.IsCompleted) await sending;

        async Task Send()
        {
            var up = new byte[UpstreamFrames.HeaderSize + 16 * 1024];
            var payload = framed ? up.AsMemory(UpstreamFrames.HeaderSize) : up.AsMemory();
            try
            {
                int read;
                while ((read = await client.ReadAsync(payload, ct)) > 0)
                    await engine.SendAsync(framed ? UpstreamFrames.Seal(up, read) : up.AsMemory(0, read), ct);
                if (framed) await engine.SendAsync(UpstreamFrames.End, ct);
                else engine.Shutdown(SocketShutdown.Send);
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or OperationCanceledException) { }
        }
    }

    // What was read of the client before Carry, sent as Carry sends.
    public static async Task Send(Socket engine, byte[] data, bool framed, CancellationToken ct)
    {
        if (!framed)
        {
            await engine.SendAsync(data, ct);
            return;
        }
        var frame = new byte[UpstreamFrames.HeaderSize + UpstreamFrames.MaxPayload];
        for (var at = 0; at < data.Length; at += UpstreamFrames.MaxPayload)
        {
            var length = Math.Min(UpstreamFrames.MaxPayload, data.Length - at);
            data.AsSpan(at, length).CopyTo(frame.AsSpan(UpstreamFrames.HeaderSize));
            await engine.SendAsync(UpstreamFrames.Seal(frame, length), ct);
        }
    }

    // One side finishing is passed on as a half-close, and the other direction keeps flowing until it ends too.
    static async Task Copy(Socket from, Socket to)
    {
        var buffer = new byte[16 * 1024];
        try
        {
            while (true)
            {
                var n = await from.ReceiveAsync(buffer);
                if (n == 0) break;
                await to.SendAsync(buffer.AsMemory(0, n));
            }
        }
        catch (SocketException) { }
        try { to.Shutdown(SocketShutdown.Send); }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
    }
}
