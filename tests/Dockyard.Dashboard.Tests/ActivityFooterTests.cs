using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Shell;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Kind", "Ui")]
[Trait("Component", "Notices")]
public sealed class ActivityFooterTests
{
    [Fact]
    public async Task The_footer_shows_the_first_line_of_a_message_and_the_log_keeps_all_of_it()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ActivityFooterTests).Assembly);
        await session.Dispatch(() =>
        {
            var activity = new ActivityLog();
            activity.Note("contoso-web could not be removed:\nError response from daemon: conflict\nunable to remove", ActivityKind.Error);

            Assert.Equal("contoso-web could not be removed:", activity.Current);
            Assert.Contains("unable to remove", activity.Lines[^1].ToString());
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Clearing_the_log_clears_finished_work_and_errors_from_the_footer()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ActivityFooterTests).Assembly);
        await session.Dispatch(() =>
        {
            var activity = new ActivityLog();
            using (activity.Working("Removing contoso-web")) { }
            activity.Note("contoso-web could not be found", ActivityKind.Error);

            activity.ClearCommand.Execute(null);

            Assert.Empty(activity.Lines);
            Assert.False(activity.HasLines);
            Assert.Equal("Ready", activity.Current);
            Assert.False(activity.CurrentIsError);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Work_that_still_runs_stays_in_the_log_and_the_footer_until_it_ends()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ActivityFooterTests).Assembly);
        await session.Dispatch(() =>
        {
            var activity = new ActivityLog();
            var engine = activity.Working("Starting the Linux engine");
            activity.Note("waiting for dockerd");
            activity.Note("contoso-web could not be found", ActivityKind.Error);

            activity.ClearCommand.Execute(null);

            Assert.Equal(["Starting the Linux engine"], activity.Lines.Select(l => l.Text));
            Assert.Equal("Starting the Linux engine", activity.Current);
            Assert.False(activity.CurrentIsError);
            Assert.True(activity.IsWorking);

            engine.Dispose();
            Assert.False(activity.IsWorking);
            Assert.Equal("Ready", activity.Current);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_status_bar_of_the_window_shows_ready_after_clear()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ActivityFooterTests).Assembly);
        await session.Dispatch(() =>
        {
            var vm = TestShell.New();
            var window = new MainWindow { DataContext = vm };
            window.Show();
            try
            {
                vm.Notices.Activity.Note("contoso-web could not be found", ActivityKind.Error);
                Dispatcher.UIThread.RunJobs();
                var footer = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "contoso-web could not be found");
                Assert.Contains("activityerror", footer.Classes);

                var clear = window.GetLogicalDescendants().OfType<Button>().Single(b => b.Command == vm.Notices.Activity.ClearCommand);
                clear.Command!.Execute(null);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal("Ready", footer.Text);
                Assert.DoesNotContain("activityerror", footer.Classes);
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);
    }
}