using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Controls;
using Dockyard.Dashboard.Parts.Logs;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Kind", "Ui")]
[Trait("Component", "Containers")]
[Trait("Component", "Logs")]
public sealed class ContainerLogsAndStateTests
{
    static ContainerItem Stopped(string state, string status)
    {
        var item = new ContainerItem("1");
        item.Update(new ContainerSummary { Id = "1", Names = ["/web"], Image = "nginx", State = state, Status = status, Ports = [] });
        return item;
    }

    [Theory]
    [InlineData("exited", "Exited (1) 3 minutes ago", true, "Failed (code 1) 3 minutes ago", "Failed with exit code 1")]
    [InlineData("exited", "Exited (0) 2 hours ago", false, "Stopped 2 hours ago", "Stopped")]
    [InlineData("exited", "Exited (143) 5 seconds ago", false, "Stopped 5 seconds ago", "Stopped")]
    [InlineData("exited", "Exited (137) About a minute ago", false, "Stopped About a minute ago", "Stopped")]
    [InlineData("created", "Created", false, "Never started", "Never started")]
    [InlineData("running", "Up 3 hours", false, "", "Running")]
    public void A_stopped_row_tells_a_failure_from_a_stop(string state, string status, bool failed, string text, string name)
    {
        var item = Stopped(state, status);

        Assert.Equal(failed, item.Failed);
        Assert.Equal(text, item.StateText);
        Assert.Equal(name, item.StateName);
    }

    [Fact]
    public void The_charts_have_a_stated_top()
    {
        var item = Stopped("running", "Up 1 minute");
        item.ApplyUsage(new ContainerUsage(0.3, 50_000_000, 2_000_000_000));
        Assert.Equal(100, item.CpuScale);
        Assert.Equal(2_000_000_000, item.MemoryScale);
        Assert.Equal("of 100 %", item.CpuScaleText);

        item.ApplyUsage(new ContainerUsage(240, 50_000_000, 0));
        Assert.Equal(300, item.CpuScale);
        Assert.StartsWith("chart top", item.MemoryScaleText);
    }

    [Fact]
    public async Task An_empty_log_says_why_and_a_failure_is_a_notice_with_a_retry()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ContainerLogsAndStateTests).Assembly);
        await session.Dispatch(() =>
        {
            var logs = new LogsViewModel();
            Assert.True(logs.IsEmpty);
            Assert.Equal("No output yet.", logs.EmptyText);

            logs.Receive(new LogLine(LogStream.Stdout, null, "ready"));
            logs.Flush();
            Assert.False(logs.IsEmpty);

            logs.Search = "nothing like it";
            Assert.True(logs.IsEmpty);
            Assert.Equal("No lines match the filter.", logs.EmptyText);

            logs.Failed("web", "unexpected EOF");
            Assert.True(logs.HasProblem);
            Assert.Equal("Dockyard stopped reading the logs of web.", logs.Problem);
            Assert.Equal("unexpected EOF", logs.ProblemDetail);
            Assert.NotNull(logs.RetryCommand);
            logs.Dispose();
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Scrolling_up_stops_following_and_the_newest_line_starts_it_again()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ContainerLogsAndStateTests).Assembly);
        await session.Dispatch(() =>
        {
            var logs = new LogsViewModel();
            Assert.True(logs.Follow);
            logs.ReportScroll(null, atEnd: false);
            Assert.False(logs.Follow);
            logs.ReportScroll(null, atEnd: true);
            Assert.True(logs.Follow);
            logs.Dispose();
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_growing_list_stays_where_a_person_scrolled_it_until_they_are_back_at_the_end()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ContainerLogsAndStateTests).Assembly);
        await session.Dispatch(() =>
        {
            var lines = new ObservableCollection<string>(Enumerable.Range(0, 300).Select(i => $"line {i}"));
            var list = new FollowingLogList
            {
                FollowsItems = true,
                ItemsSource = lines,
                ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((line, _) => new TextBlock { Text = line, Height = 18 }),
            };
            var window = new Window { Width = 600, Height = 300, Content = list };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var viewer = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            bool AtEnd() => viewer.Offset.Y + viewer.Viewport.Height >= viewer.Extent.Height - 1;
            Assert.True(AtEnd());

            viewer.Offset = viewer.Offset.WithY(18 * 50);
            Dispatcher.UIThread.RunJobs();
            lines.Add("newest");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(18 * 50, viewer.Offset.Y);

            viewer.Offset = viewer.Offset.WithY(viewer.Extent.Height - viewer.Viewport.Height);
            Dispatcher.UIThread.RunJobs();
            lines.Add("newer still");
            Dispatcher.UIThread.RunJobs();
            Assert.True(AtEnd());
            window.Close();
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void A_project_without_recorded_files_takes_the_one_picked_for_it()
    {
        var dir = Directory.CreateTempSubdirectory("dy-compose").FullName;
        var file = Path.Combine(dir, "compose.yaml");
        File.WriteAllText(file, "services: {}");
        var item = new ContainerItem("1");
        item.Update(new ContainerSummary
        {
            Id = "1",
            Names = ["/shop-api-1"],
            Image = "api",
            State = "running",
            Status = "Up",
            Ports = [],
            Labels = new() { [ContainerItem.ProjectLabel] = "shop", [ContainerItem.ServiceLabel] = "api" },
        });

        Assert.False(ComposeCatalog.Build([item], []).Single().CanUp);
        var shop = ComposeCatalog.Build([item], [new RecentCompose { Path = file, Project = "shop" }]).Single();
        Assert.True(shop.CanUp);
        Assert.Equal([file], shop.ConfigFiles);
        Assert.Single(shop.Services);
        Directory.Delete(dir, recursive: true);
    }
}
