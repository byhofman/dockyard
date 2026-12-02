using Avalonia.Headless;
using Avalonia.Threading;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Parts.Logs;
using Dockyard.Dashboard.Shell;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Kind", "Ui")]
[Trait("Component", "Notices")]
[Trait("Component", "Logs")]
public sealed class ToastAndEngineDownTests
{
    [Fact]
    public async Task Failures_stay_until_dismissed_with_the_oldest_giving_way_and_point_to_the_activity()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ToastAndEngineDownTests).Assembly);
        await session.Dispatch(() =>
        {
            var shell = TestShell.New();
            foreach (var n in Enumerable.Range(1, 4)) shell.Notices.ShowError($"failure {n}");
            Assert.Equal(["failure 2", "failure 3", "failure 4"], shell.Notices.Toasts.Select(t => t.Message));

            shell.ShowActivityCommand.Execute(null);
            Assert.True(shell.Notices.Activity.IsOpen);
            Assert.True(shell.Logs.SelectedIsActivity);
        }, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Show_in_activity_shows_the_activity_whichever_logs_were_shown_before(bool sideBySide)
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ToastAndEngineDownTests).Assembly);
        await session.Dispatch(() =>
        {
            var shell = TestShell.New();
            shell.Notices.Activity.Note("the activity");
            foreach (var name in new[] { "web-1", "worker-1" })
                shell.Logs.Tabs.Add(new LogTab(name, name, new LogsViewModel(), null));
            shell.Logs.Selected = shell.Logs.Tabs[^1];
            if (sideBySide)
            {
                shell.Logs.Tabs[0].IsShown = false;
                shell.Logs.SideBySide = true;
            }
            shell.Notices.Activity.IsOpen = true;
            var window = new MainWindow(WindowChrome.For(HostOs.Windows)) { DataContext = shell, Width = 1200, Height = 800 };
            window.Show();
            Render();
            Assert.False(ActivityShown(window));

            shell.Notices.Activity.IsOpen = false;
            Render();
            shell.ShowActivityCommand.Execute(null);
            Render();

            Assert.True(shell.Logs.SelectedIsActivity);
            Assert.True(ActivityShown(window));
            Assert.Equal([shell.Logs.Tabs[0]], shell.Logs.Tabs.Where(t => t.IsSelected));
            window.Close();
        }, TestContext.Current.CancellationToken);

        static void Render()
        {
            for (var i = 0; i < 3; i++)
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
            }
        }

        static bool ActivityShown(Avalonia.Controls.Window window) =>
            Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.ListBox>()
                .Any(l => l.Classes.Contains("activitylist") && l.IsEffectivelyVisible && l.Bounds.Height > 0);
    }

    [Fact]
    public async Task Every_section_says_the_engine_is_down_but_settings_does_not()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ToastAndEngineDownTests).Assembly);
        await session.Dispatch(() =>
        {
            var shell = TestShell.New();
            typeof(Dockyard.Dashboard.Store.EngineSession).GetProperty(nameof(Dockyard.Dashboard.Store.EngineSession.State))!
                .SetValue(shell.Session, Dockyard.Dashboard.Store.SessionState.Unavailable);
            foreach (var section in shell.Sections)
            {
                shell.CurrentSection = section;
                Assert.True(shell.ShowsEngineDown, section.Title);
            }
            shell.ShowSection(SectionId.Settings);
            Assert.False(shell.ShowsEngineDown);
        }, TestContext.Current.CancellationToken);
    }
}
