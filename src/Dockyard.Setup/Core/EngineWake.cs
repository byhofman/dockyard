using Dockyard.Engine;

namespace Dockyard.Core;

// A connection to an engine that stopped for being idle: a docker command starts it and goes on once it runs. Dockyard's
// own apps ask on their own, every few seconds, and would keep it running, so they are told it is stopped.
static class EngineWake
{
    public const string Stopped = "The Linux engine stopped after being idle. The next docker command starts it again.";

    // What to send the engine before the rest of the connection, or null when the client was answered here.
    public static async Task<byte[]?> Admit(Stream client, Func<CancellationToken, Task<string?>> start, CancellationToken ct)
    {
        var head = await RequestHead.Read(client, ct);
        if (head.Length == 0) return null;
        var problem = RequestHead.FromDockyard(head) ? Stopped : await start(ct);
        if (problem is null) return head;
        await client.WriteAsync(RequestHead.Stopped(problem), ct);
        await client.FlushAsync(ct);
        return null;
    }
}
