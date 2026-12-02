namespace Dockyard.Agent;

// Who answers for container names: dockyard-dns and dockyard-proxy when they run, the agent's own servers when their
// images cannot be had or the engine does not answer. Both listen on the same ports, so only one of them runs at a time.
sealed class NameServices(Func<CancellationToken, Task<bool>> engineAnswers, Func<CancellationToken, Task<bool>> startContainers,
    IReadOnlyList<Func<CancellationToken, Task>> contained, IReadOnlyList<Func<CancellationToken, Task>> fallback, Action<string> log)
{
    // dockerd started next to the agent answers once it has loaded its containers; 14 seconds on a laptop after an update.
    public TimeSpan EngineWait { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan Poll { get; init; } = TimeSpan.FromSeconds(2);

    public async Task Run(CancellationToken ct)
    {
        var answers = await WaitForEngine(EngineWait, ct);
        while (true)
        {
            if (answers && await startContainers(ct))
            {
                await Serve(contained, ct);
                return;
            }
            // The engine answers and the containers still did not start: their images cannot be had. Services.Start
            // removed them, so nothing else wants these ports.
            if (answers && await engineAnswers(ct))
            {
                await Serve(fallback, ct);
                return;
            }
            log("the Docker engine does not answer yet; the agent answers for container names until it does");
            if (!await ServeUntilEngineAnswers(ct)) return;
            log("the Docker engine answers: container names move to the DNS and proxy containers");
            answers = true;
        }
    }

    async Task<bool> WaitForEngine(TimeSpan? limit, CancellationToken ct)
    {
        var until = DateTime.UtcNow + limit;
        while (!await engineAnswers(ct))
        {
            if (DateTime.UtcNow >= until) return false;
            await Task.Delay(Poll, ct);
        }
        return true;
    }

    // dockerd's restart policy brings the containers back as soon as it answers, and they would loop on ports the agent
    // holds; the agent lets go of every one of them before the containers are started.
    async Task<bool> ServeUntilEngineAnswers(CancellationToken ct)
    {
        using var serving = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var running = fallback.Select(start => start(serving.Token)).ToList();
        var engine = WaitForEngine(null, serving.Token);
        var first = await Task.WhenAny([.. running, engine]);
        serving.Cancel();
        if (first != engine)
        {
            try { await engine; } catch (OperationCanceledException) { }
            await first;
            return false;
        }
        foreach (var service in running)
        {
            try { await service; }
            catch (OperationCanceledException) { }
        }
        ct.ThrowIfCancellationRequested();
        return true;
    }

    static async Task Serve(IReadOnlyList<Func<CancellationToken, Task>> services, CancellationToken ct)
    {
        var running = services.Select(start => start(ct)).ToList();
        await await Task.WhenAny(running);
    }
}
