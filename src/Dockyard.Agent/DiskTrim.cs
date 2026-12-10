namespace Dockyard.Agent;

// Space freed inside the VM reaches the Mac's sparse disk images only once ext4 discards it. The disks are mounted without
// discard, which would slow every delete, so the agent trims instead: shortly after boot, whenever free space on the data
// disk grew by GrowthBytes since the last trim (a prune, a removed image or volume, a build cache cleaned up), and hourly.
sealed class DiskTrim(Func<string, long?> freeBytes, Func<string, Task<(int Code, string Output)>> trim, Func<DateTime> now, Action<string> log)
{
    public const string DataMount = "/var/lib/docker";
    public static readonly string[] Mounts = [DataMount, "/"];
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan FirstAfter = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan Every = TimeSpan.FromHours(1);
    public const long GrowthBytes = 1L << 30;

    readonly DateTime started = now();
    DateTime? lastTrim;
    // The least free space seen since the last trim: what was freed since is measured from there.
    long? lowest;

    public static Task Run(Action<string> log, CancellationToken ct) =>
        new DiskTrim(Free, async mount => await Processes.Output("fstrim", ["-v", mount]), () => DateTime.UtcNow, log).Loop(ct);

    async Task Loop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(CheckEvery, ct);
            await TrimIfDue();
        }
    }

    public async Task<bool> TrimIfDue()
    {
        if (Why() is not { } why) return false;
        lastTrim = now();
        lowest = freeBytes(DataMount);
        foreach (var mount in Mounts)
        {
            var (code, output) = await trim(mount);
            log(code == 0 ? $"trimmed ({why}): {output.Trim()}" : $"fstrim {mount} failed with exit code {code} ({why}): {output.Trim()}");
        }
        return true;
    }

    string? Why()
    {
        var free = freeBytes(DataMount);
        if (free is { } f) lowest = lowest is { } l ? Math.Min(l, f) : f;
        if (lastTrim is not { } last) return now() - started >= FirstAfter ? "after boot" : null;
        if (free is { } current && lowest is { } low && current - low >= GrowthBytes) return $"{(current - low) / (1L << 20)} MiB freed";
        return now() - last >= Every ? "hourly" : null;
    }

    static long? Free(string mount)
    {
        try { return new DriveInfo(mount).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
