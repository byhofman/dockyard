namespace Dockyard.Agent;

static class DiskTrim
{
    static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    public static async Task Run(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(Interval, ct);
            try { await Processes.Exit("fstrim", ["/var/lib/docker"]); } catch (Exception) { }
        }
    }
}
