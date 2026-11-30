using Avalonia.Headless;
using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Shell;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Tests;

// They change the remembered setting every log starts from, so nothing else runs meanwhile.
[CollectionDefinition(nameof(LogTimestampTests), DisableParallelization = true)]
public sealed class LogTimestampCollection;

[Collection(nameof(LogTimestampTests))]
public sealed class LogTimestampTests : IDisposable
{
    public void Dispose() => DashboardSettings.KeepInMemory();

    static readonly DateTimeOffset At = new(2026, 11, 30, 9, 15, 42, 123, TimeSpan.Zero);
    static string Local => At.ToLocalTime().ToString("HH:mm:ss.fff");

    static LogsViewModel With(params LogLine[] lines)
    {
        var logs = new LogsViewModel();
        foreach (var line in lines) logs.Receive(line);
        logs.Flush();
        return logs;
    }

    [Fact]
    public async Task Timestamps_put_the_time_each_line_was_logged_at_before_it_and_leave_lines_without_one_alone()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(LogTimestampTests).Assembly);
        await session.Dispatch(() =>
        {
            DashboardSettings.KeepInMemory();
            var logs = With(new LogLine(LogStream.Stdout, At, "web | ready"), new LogLine(LogStream.Stderr, null, "Dockyard stopped reading these logs"));
            Assert.Equal(["web | ready", "Dockyard stopped reading these logs"], logs.Rows.Select(r => r.Text));

            logs.ShowTimestamps = true;

            Assert.Equal([$"{Local}  web | ready", "Dockyard stopped reading these logs"], logs.Rows.Select(r => r.Text));
            Assert.Equal(At, logs.Rows[0].Time);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Logs_opened_later_start_the_way_timestamps_were_last_left()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(LogTimestampTests).Assembly);
        await session.Dispatch(() =>
        {
            DashboardSettings.KeepInMemory();
            Assert.False(new LogsViewModel().ShowTimestamps);

            new LogsViewModel().ShowTimestamps = true;

            Assert.True(DashboardSettings.Current.ShowLogTimestamps);
            Assert.True(new LogsViewModel().ShowTimestamps);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_panel_s_timestamps_go_for_every_log_in_it_and_for_the_ones_opened_after()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(LogTimestampTests).Assembly);
        await session.Dispatch(() =>
        {
            DashboardSettings.KeepInMemory();
            var panel = new LogPanel(new ActivityLog());
            var a = With(new LogLine(LogStream.Stdout, At, "a"));
            var b = With(new LogLine(LogStream.Stdout, At, "b"));
            panel.Tabs.Add(new LogTab("a", "a", a, null));
            panel.Tabs.Add(new LogTab("b", "b", b, null));

            panel.ToggleTimestampsCommand.Execute(null);

            Assert.True(panel.ShowTimestamps);
            Assert.True(a.ShowTimestamps);
            Assert.True(b.ShowTimestamps);
            Assert.Equal($"{Local}  b", b.Rows.Single().Text);
            Assert.True(new LogPanel(new ActivityLog()).ShowTimestamps);

            panel.ShowTimestamps = false;
            Assert.Equal("a", a.Rows.Single().Text);
        }, TestContext.Current.CancellationToken);
    }
}
