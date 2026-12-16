using System.Net.Sockets;
using Dockyard.Engine;

namespace Dockyard.Agent;

// A connection to the engine's socket, piped both ways; a command from outside Dockyard counts as use for the saver.
// With bindSource, a container's creation gets the bind sources the engine can use (CreateRequests).
static class DockerProxy
{
    public static async Task Serve(IConnection client, string dockerSocket, CancellationToken ct, Func<string, string?>? bindSource = null, ResourceSaver? saver = null)
    {
        if (saver is null)
        {
            await Pipe(client, dockerSocket, bindSource, ct);
            return;
        }
        var head = await RequestHead.Read(client.Stream, ct);
        if (head.Length == 0) return;
        using (RequestHead.FromDockyard(head) ? null : saver.Command())
            await Pipe(new PrefixedConnection(client, head), dockerSocket, bindSource, ct);
    }

    static async Task Pipe(IConnection client, string dockerSocket, Func<string, string?>? bindSource, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var docker = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                await docker.ConnectAsync(new UnixDomainSocketEndPoint(dockerSocket), ct);
            }
            catch (SocketException) when (attempt < 100)
            {
                docker.Dispose();
                await Task.Delay(200, ct);
                continue;
            }
            catch
            {
                docker.Dispose();
                throw;
            }
            using var engine = new SocketConnection(docker);
            if (bindSource is not null) await Pump.Both(client, engine, (from, to) => CreateRequests.Copy(from, to, bindSource, ct), ct);
            else await Pump.Both(client, engine, ct);
            return;
        }
    }
}
