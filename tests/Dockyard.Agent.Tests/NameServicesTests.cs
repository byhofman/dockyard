namespace Dockyard.Agent.Tests;

/// <summary>Whether the DNS and proxy containers or the agent's own servers answer for names, and that never both.</summary>
[Trait("Kind", "Unit")]
[Trait("Component", "Agent.NameServices")]
public sealed class NameServicesTests
{
    static readonly int[] Ports = [53, 2380, 2381, 2382, 2383];

    // The ports both sides listen on. A bind to a port someone else holds fails, as "address already in use" does.
    readonly Dictionary<int, string> owners = [];
    volatile bool engineUp;
    int starts;

    bool Bind(string owner)
    {
        lock (owners)
        {
            if (Ports.Any(p => owners.TryGetValue(p, out var o) && o != owner)) return false;
            foreach (var port in Ports) owners[port] = owner;
            return true;
        }
    }

    void Release(string owner)
    {
        lock (owners)
            foreach (var port in Ports.Where(p => owners.GetValueOrDefault(p) == owner)) owners.Remove(port);
    }

    string? Owner()
    {
        lock (owners) return Ports.Select(owners.GetValueOrDefault).Distinct().SingleOrDefault();
    }

    async Task Fallback(CancellationToken ct)
    {
        if (!Bind("agent")) throw new InvalidOperationException("address already in use");
        try { await Task.Delay(Timeout.Infinite, ct); }
        finally { Release("agent"); }
    }

    NameServices Services(TimeSpan engineWait) => new(
        _ => Task.FromResult(engineUp),
        _ =>
        {
            Interlocked.Increment(ref starts);
            return Task.FromResult(engineUp && Bind("containers"));
        },
        [ct => Task.Delay(Timeout.Infinite, ct)],
        [Fallback],
        _ => { })
    {
        EngineWait = engineWait,
        Poll = TimeSpan.FromMilliseconds(10),
    };

    static async Task Until(Func<bool> condition)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "timed out");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task A_slowly_starting_engine_ends_with_the_containers_and_never_the_fallback()
    {
        using var cts = new CancellationTokenSource();
        var run = Services(TimeSpan.FromSeconds(30)).Run(cts.Token);

        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Null(Owner());
        engineUp = true;
        await Until(() => Owner() == "containers");

        Assert.Equal(1, starts);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public async Task An_engine_that_answers_after_the_fallback_gets_the_ports_from_the_agent()
    {
        using var cts = new CancellationTokenSource();
        var run = Services(TimeSpan.FromMilliseconds(50)).Run(cts.Token);
        await Until(() => Owner() == "agent");

        // dockerd's restart policy brings the containers back while the agent still holds their ports.
        Assert.False(Bind("containers"));
        engineUp = true;
        await Until(() => Owner() == "containers");

        Assert.Equal(1, starts);
        Assert.False(run.IsCompleted);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public async Task An_engine_that_never_answers_keeps_the_agent_answering()
    {
        using var cts = new CancellationTokenSource();
        var run = Services(TimeSpan.FromMilliseconds(50)).Run(cts.Token);
        await Until(() => Owner() == "agent");

        await Task.Delay(300, TestContext.Current.CancellationToken);

        Assert.Equal("agent", Owner());
        Assert.Equal(0, starts);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Null(Owner());
    }
}
