namespace Dockyard.Agent.Tests;

/// <summary>When the agent trims the VM's disks, so space freed inside it goes back to the Mac.</summary>
[Trait("Kind", "Unit")]
[Trait("Component", "Agent.DiskTrim")]
[Trait("Component", "Agent.ResourceSaver")]
public sealed class DiskTrimTests
{
    DateTime now = new(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc);
    long free = 10L << 30;
    readonly List<string> trimmed = [];
    readonly List<string> logged = [];

    DiskTrim Trim(int exitCode = 0) => new(_ => free, mount =>
    {
        trimmed.Add(mount);
        return Task.FromResult((exitCode, $"{mount}: 1 bytes trimmed"));
    }, () => now, logged.Add);

    [Fact]
    public async Task Both_disks_are_trimmed_shortly_after_boot_and_not_before()
    {
        var trim = Trim();
        Assert.False(await trim.TrimIfDue());
        now += DiskTrim.FirstAfter;
        Assert.True(await trim.TrimIfDue());
        Assert.Equal(DiskTrim.Mounts, trimmed);
        Assert.Contains(logged, l => l.Contains("after boot"));
    }

    [Fact]
    public async Task A_gibibyte_freed_since_the_last_trim_is_trimmed_at_the_next_check()
    {
        var trim = Trim();
        now += DiskTrim.FirstAfter;
        await trim.TrimIfDue();
        trimmed.Clear();
        free -= 3L << 30;
        now += DiskTrim.CheckEvery;
        Assert.False(await trim.TrimIfDue());
        free += 4L << 30;
        now += DiskTrim.CheckEvery;
        Assert.True(await trim.TrimIfDue());
        Assert.Contains(logged, l => l.Contains("4096 MiB freed"));
    }

    [Fact]
    public async Task Less_than_a_gibibyte_freed_waits_for_the_hourly_trim()
    {
        var trim = Trim();
        now += DiskTrim.FirstAfter;
        await trim.TrimIfDue();
        free += 512L << 20;
        now += DiskTrim.CheckEvery;
        Assert.False(await trim.TrimIfDue());
        now += DiskTrim.Every;
        Assert.True(await trim.TrimIfDue());
        Assert.Contains(logged, l => l.Contains("hourly"));
    }

    [Fact]
    public async Task A_failed_trim_is_logged_with_its_exit_code()
    {
        var trim = Trim(exitCode: 1);
        now += DiskTrim.FirstAfter;
        await trim.TrimIfDue();
        Assert.Contains(logged, l => l.Contains("failed with exit code 1"));
    }

    [Theory]
    [InlineData(0, 4L << 20, true)]
    [InlineData(1, 4L << 20, false)]
    [InlineData(1, 512L << 10, true)]
    public void Memory_is_reported_every_few_seconds_and_every_second_while_it_runs_low(long tick, long availableKb, bool due) =>
        Assert.Equal(due, MemoryReport.Due(tick, availableKb));
}
