namespace Dockyard.Agent;

// The VM's memory, and how long the engine has been idle, every few seconds to the Mac.
static class MemoryReport
{
    public const string MemInfo = "/proc/meminfo";
    static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    public static async Task Run(Action<ControlMessage> send, ResourceSaver? saver, string memInfo, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var info = MemoryInfo.Parse(await File.ReadAllTextAsync(memInfo, ct));
            send(new ControlMessage { Type = ControlTypes.Memory, TotalKb = info.TotalKb, AvailableKb = info.AvailableKb, IdleSeconds = (long?)saver?.Idle?.TotalSeconds });
            await Task.Delay(Interval, ct);
        }
    }
}
