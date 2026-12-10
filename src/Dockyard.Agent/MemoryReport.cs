namespace Dockyard.Agent;

// The VM's memory, and how long the engine has been idle, to the Mac: every few seconds, and every second while memory
// runs low, so a burst of container starts after the balloon took memory back gets it returned before it runs out.
static class MemoryReport
{
    public const string MemInfo = "/proc/meminfo";
    static readonly TimeSpan Sample = TimeSpan.FromSeconds(1);
    const int ReportEvery = 5;
    public const long LowKb = 1024 * 1024;

    public static async Task Run(Action<ControlMessage> send, ResourceSaver? saver, string memInfo, CancellationToken ct)
    {
        for (var tick = 0L; !ct.IsCancellationRequested; tick++)
        {
            var info = MemoryInfo.Parse(await File.ReadAllTextAsync(memInfo, ct));
            if (Due(tick, info.AvailableKb))
                send(new ControlMessage { Type = ControlTypes.Memory, TotalKb = info.TotalKb, AvailableKb = info.AvailableKb, IdleSeconds = (long?)saver?.Idle?.TotalSeconds });
            await Task.Delay(Sample, ct);
        }
    }

    public static bool Due(long tick, long availableKb) => tick % ReportEvery == 0 || availableKb < LowKb;
}
