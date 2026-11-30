using Dockyard.Engine;

namespace Dockyard.Agent;

// The engine is idle while no container of the user's runs and no docker command is connected: Dockyard's own containers
// run all the time, and its apps poll and watch the engine whether anyone uses it or not. A kind cluster's nodes are
// containers, so a running cluster is in use. Once idle for FreeAfter, Linux drops its page cache and compacts what is
// left, so the VM has whole free pages to give back: WSL's kernel reports them to Windows, and on the Mac the balloon
// takes them.
sealed class ResourceSaver(Func<DateTime> now, Func<CancellationToken, Task<bool>> containersRun, Func<Task> free, Action<string> log)
{
    public static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(15);

    readonly object gate = new();
    int commands;
    bool containers;
    DateTime idleSince = now();
    DateTime? freedFor;

    // Null: never. The host says what it is, from Dockyard's settings, and an agent it has not told yet frees nothing.
    public TimeSpan? FreeAfter { get; set; }

    public static ResourceSaver ForEngine(Func<DockerClient> connect, Action<string> log) =>
        new(() => DateTime.UtcNow, async ct =>
        {
            using var docker = connect();
            return (await docker.ListContainersAsync(all: false, ct)).Any(c => c.Labels?.ContainsKey(Services.ServiceLabel) != true);
        }, FreeMemory, log);

    public TimeSpan? Idle
    {
        get
        {
            lock (gate) return Busy ? null : now() - idleSince;
        }
    }

    bool Busy => commands > 0 || containers;

    // A docker command's connection, for as long as it is open: a pull or a build runs without a container.
    public IDisposable Command()
    {
        lock (gate) commands++;
        return new Release(this);
    }

    sealed class Release(ResourceSaver saver) : IDisposable
    {
        int done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref done, 1) == 1) return;
            lock (saver.gate) saver.Become(() => saver.commands--);
        }
    }

    public void ContainersRun(bool running)
    {
        lock (gate) Become(() => containers = running);
    }

    void Become(Action change)
    {
        var wasBusy = Busy;
        change();
        if (wasBusy && !Busy) idleSince = now();
    }

    // Once per idle stretch: what is freed stays free until something runs again.
    public async Task<bool> FreeIfDue()
    {
        lock (gate)
        {
            if (Busy || FreeAfter is not { } after || now() - idleSince < after || freedFor == idleSince) return false;
            freedFor = idleSince;
        }
        log($"idle for {(int)(now() - idleSince).TotalMinutes} minutes: freeing memory");
        await free();
        return true;
    }

    public async Task Run(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { ContainersRun(await containersRun(ct)); }
            catch (Exception e) when (e is not OperationCanceledException) { ContainersRun(true); }
            await FreeIfDue();
            await Task.Delay(CheckEvery, ct);
        }
    }

    // Dirty pages first, as drop_caches leaves those; then whole free pages out of what is left.
    static async Task FreeMemory()
    {
        try
        {
            await Agent.Exit("sync", []);
            File.WriteAllText("/proc/sys/vm/drop_caches", "3");
            File.WriteAllText("/proc/sys/vm/compact_memory", "1");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
