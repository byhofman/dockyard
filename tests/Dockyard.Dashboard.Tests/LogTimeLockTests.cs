using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Controls;
using Dockyard.Dashboard.Parts.Logs;
using Dockyard.Dashboard.Shell;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Ui")]
[Trait("Kind", "Unit")]
[Trait("Component", "Logs")]
public sealed class LogTimeLockTests
{
    static readonly DateTimeOffset Start = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);

    static LogRow Row(double seconds) => new(AnsiLine.From($"at {seconds}"), false, Start.AddSeconds(seconds));
    static LogRow Untimed() => new(AnsiLine.From("Dockyard stopped reading these logs"), true);

    // A line every interval seconds from the start, count of them.
    static List<LogRow> Every(double interval, int count) => [.. Enumerable.Range(0, count).Select(i => Row(i * interval))];

    [Fact]
    public void The_nearest_row_is_found_on_either_side_of_the_moment()
    {
        List<LogRow> rows = [Row(0), Row(10), Row(20), Row(30)];

        Assert.Equal(1, LogTimes.Nearest(rows, Start.AddSeconds(10)));
        Assert.Equal(1, LogTimes.Nearest(rows, Start.AddSeconds(14)));
        Assert.Equal(2, LogTimes.Nearest(rows, Start.AddSeconds(16)));
        Assert.Equal(0, LogTimes.Nearest(rows, Start.AddSeconds(-60)));
        Assert.Equal(3, LogTimes.Nearest(rows, Start.AddSeconds(600)));
        Assert.Null(LogTimes.Nearest([], Start));
    }

    [Fact]
    public void Rows_without_a_time_are_stepped_over()
    {
        List<LogRow> rows = [Untimed(), Row(0), Untimed(), Untimed(), Row(10), Untimed(), Row(20), Untimed()];

        Assert.Equal(4, LogTimes.Nearest(rows, Start.AddSeconds(9)));
        Assert.Equal(6, LogTimes.Nearest(rows, Start.AddSeconds(25)));
        Assert.Equal(1, LogTimes.Nearest(rows, Start.AddSeconds(-1)));
        Assert.Null(LogTimes.Nearest([Untimed(), Untimed()], Start));
        Assert.Equal(Start.AddSeconds(10), LogTimes.From(rows, 2, 5));
        Assert.Null(LogTimes.From(rows, 2, 3));
    }

    [Fact]
    public void A_slow_log_goes_to_its_line_nearest_the_moment_a_fast_one_is_at()
    {
        var fast = Every(0.1, 10_000);
        var slow = Every(7, 200);

        var moment = fast[4_321].Time!.Value;

        Assert.Equal(62, LogTimes.Nearest(slow, moment));
        Assert.Equal(4_321, LogTimes.Nearest(fast, moment));
    }

    static (LogPanel Panel, LogsViewModel A, LogsViewModel B) TwoSideBySide()
    {
        var panel = new LogPanel(new ActivityLog());
        var a = new LogsViewModel();
        var b = new LogsViewModel();
        panel.Tabs[0].IsShown = false;
        panel.Tabs.Add(new LogTab("a", "a", a, null));
        panel.Tabs.Add(new LogTab("b", "b", b, null));
        panel.SideBySide = true;
        return (panel, a, b);
    }

    [Fact]
    public async Task Scrolling_one_log_side_by_side_takes_the_others_to_its_moment_and_the_newest_line_brings_back_following()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(LogTimeLockTests).Assembly);
        await session.Dispatch(() =>
        {
            var (panel, a, b) = TwoSideBySide();
            List<DateTimeOffset> asked = [];
            b.ScrollToTimeRequested += asked.Add;
            // b scrolling itself in answer reports nothing back to a: no loop.
            b.ScrollToTimeRequested += at => b.ReportScroll(at, false);
            a.ScrollToTimeRequested += _ => Assert.Fail("a was scrolled by its own move");
            Assert.True(panel.TimeLocked);
            Assert.True(panel.ShowsTimeLock);

            panel.Sync(a, Start.AddSeconds(5), atEnd: false);
            Assert.Equal([Start.AddSeconds(5)], asked);
            Assert.False(a.Follow);
            Assert.False(b.Follow);

            panel.Sync(a, null, atEnd: false);
            Assert.Single(asked);

            panel.Sync(a, Start.AddSeconds(50), atEnd: true);
            Assert.Single(asked);
            Assert.True(a.Follow);
            Assert.True(b.Follow);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Unlocked_or_one_at_a_time_scrolling_moves_only_that_log()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(LogTimeLockTests).Assembly);
        await session.Dispatch(() =>
        {
            var (panel, a, b) = TwoSideBySide();
            var asked = 0;
            b.ScrollToTimeRequested += _ => asked++;

            panel.ToggleTimeLockCommand.Execute(null);
            Assert.False(panel.TimeLocked);
            panel.Sync(a, Start, atEnd: false);

            panel.TimeLocked = true;
            panel.SideBySide = false;
            Assert.False(panel.ShowsTimeLock);
            panel.Sync(a, Start, atEnd: false);

            Assert.Equal(0, asked);
            Assert.True(a.Follow);
            Assert.True(b.Follow);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_log_list_goes_to_a_moment_and_reports_where_a_person_scrolled_it()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(LogTimeLockTests).Assembly);
        await session.Dispatch(() =>
        {
            var logs = new LogsViewModel { Follow = false };
            foreach (var row in Every(1, 2_000)) logs.Rows.Add(row);
            var list = new FollowingLogList
            {
                Logs = logs,
                ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<LogRow>((row, _) => new TextBlock { Text = row?.Text, Height = 18 }),
            };
            var window = new Window { Width = 600, Height = 300, Content = list };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            List<(DateTimeOffset? Moment, bool AtEnd)> reported = [];
            logs.Scrolled += (_, moment, atEnd) => reported.Add((moment, atEnd));

            logs.ScrollTo(Start.AddSeconds(1_200.4));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1_200, TopRow(list));
            Assert.Empty(reported);

            var viewer = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            viewer.Offset = viewer.Offset.WithY(viewer.Offset.Y - 18 * 100);
            Dispatcher.UIThread.RunJobs();
            var (moment, atEnd) = Assert.Single(reported);
            Assert.False(atEnd);
            Assert.Equal(Start.AddSeconds(TopRow(list)), moment);
            Assert.InRange(TopRow(list), 1_000, 1_199);
            window.Close();
        }, TestContext.Current.CancellationToken);
    }

    static int TopRow(FollowingLogList list)
    {
        var viewer = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        return list.GetRealizedContainers()
            .Where(c => c.TranslatePoint(default, viewer) is { } at && at.Y + c.Bounds.Height > 0 && at.Y < viewer.Viewport.Height)
            .Min(list.IndexFromContainer);
    }
}
