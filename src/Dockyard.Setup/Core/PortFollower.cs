using Dockyard.Engine;

namespace Dockyard.Core;

// Hands apply the TCP ports the engine's running containers publish: read once, then again on every container start,
// stop and removal. While the engine cannot be read nothing is forwarded, and it is tried again after retryAfter.
sealed class PortFollower(Func<DockerClient> connect, Action<IEnumerable<int>> apply, Action<string> log, TimeSpan retryAfter)
{
    readonly FailureStretch failures = new(log, "Published ports on Windows' loopback");

    // Returns once ct is cancelled, never with an exception.
    public async Task Run(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await FollowUntilTheEventsEnd(ct); }
            catch (Exception e)
            {
                if (ct.IsCancellationRequested) return;
                failures.Failed(e);
                apply([]);
            }
            await Pause(ct);
        }
    }

    async Task FollowUntilTheEventsEnd(CancellationToken ct)
    {
        using var docker = connect();
        var since = DateTimeOffset.UtcNow.AddSeconds(-1);
        await Refresh(docker, ct);
        failures.Recovered();
        await foreach (var e in docker.EventsAsync(["container"], since, ct))
            if (e.Action is "start" or "die" or "destroy") await Refresh(docker, ct);
    }

    async Task Refresh(DockerClient docker, CancellationToken ct) =>
        apply(PublishedPorts.From(await docker.ListContainersAsync(all: false, ct)).Where(p => p.Protocol == "tcp").Select(p => p.Port));

    async Task Pause(CancellationToken ct)
    {
        try { await Task.Delay(retryAfter, ct); }
        catch (OperationCanceledException) { }
    }
}
