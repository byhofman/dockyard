using Dockyard.Shared;
using Avalonia.Headless;
using Avalonia.Threading;
using Dockyard.Dashboard.Features.Clusters;
using Dockyard.Dashboard.Shell;
using Dockyard.Engine;
using Dockyard.Hosts;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Tests;

// What used to go to the tray goes through the facade now.
public sealed class FacadeWiringTests
{
    [Fact]
    public async Task Engines_start_and_switch_through_the_facade()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FacadeWiringTests).Assembly);
        await session.Dispatch(async () =>
        {
            var setup = new RecordingSetup();
            var shell = new ShellViewModel(setup);
            await shell.StartEngine(EngineId.Linux);
            var dialog = new Dialog("Switch", "", "Switch", _ => Task.CompletedTask);
            await Assert.ThrowsAsync<TimeoutException>(() => shell.Switch(EngineId.Windows, dialog, TimeSpan.FromMilliseconds(50)));
            Assert.Equal(["start linux", "use win"], setup.Calls);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Whether_the_other_engine_stops_comes_from_the_facade_s_setting()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FacadeWiringTests).Assembly);
        await session.Dispatch(() =>
        {
            var setup = new RecordingSetup();
            setup.Set(SettingDefinitions.StopOtherEngineOnSwitch, SettingDefinitions.Off);
            var shell = new ShellViewModel(setup);
            shell.AskSwitch(EngineId.Windows);
            Assert.Contains("The Linux engine keeps running", shell.Dialog!.Message);
            shell.Dialog.CancelCommand.Execute(null);

            setup.Set(SettingDefinitions.StopOtherEngineOnSwitch, SettingDefinitions.On);
            shell.AskSwitch(EngineId.Windows);
            Assert.Contains("The Linux engine stops", shell.Dialog!.Message);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_cluster_s_certificate_authority_and_wants_come_from_the_facade()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FacadeWiringTests).Assembly);
        await session.Dispatch(async () =>
        {
            var setup = new RecordingSetup { CaPem = "chain" };
            var shell = new ShellViewModel(setup);
            Assert.Equal("chain", await shell.Clusters.ClusterCa("dev"));
            await shell.Clusters.PushWants();
            Assert.Equal(["ca dev", "wants"], setup.Calls);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_missing_tool_and_the_gear_lead_to_the_dashboard_s_own_sections()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FacadeWiringTests).Assembly);
        await session.Dispatch(() =>
        {
            var shell = new ShellViewModel(new RecordingSetup());
            shell.OpenToolsCommand.Execute(null);
            Assert.Same(shell.Settings, shell.CurrentSection);
            Assert.Same(shell.ToolsPage, shell.SettingsPage.SelectedTab!.Content);
            shell.SettingsCommand.Execute(null);
            Assert.False(shell.IsSettingsOpen);
            shell.SettingsCommand.Execute(null);
            Assert.Equal("Settings", shell.CurrentSection.Title);
            Assert.Contains("in Settings › Updates & components", ToolCheck.Missing(docker: true, compose: false, buildx: true));

            // kind is a missing tool too: its hint names Tools, and its link opens it.
            typeof(ClustersViewModel).GetField("kind", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(shell.Clusters, null);
            Assert.True(shell.Clusters.MissingKind);
            Assert.Equal("kind is not installed, so clusters cannot be made or shown. Add it in Settings › Updates & components.", shell.Clusters.Hint);
            Assert.Equal("Open Updates & components", shell.Clusters.HintLink);
            shell.ShowSection(SectionId.Images);
            shell.Clusters.HintCommand.Execute(null);
            Assert.Same(shell.Settings, shell.CurrentSection);
            Assert.Same(shell.ToolsPage, shell.SettingsPage.SelectedTab!.Content);

            // On the Windows engine kind cannot run at all, so there is nothing to install; a switch back brings the hint.
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            var windowsClient = new DockerClient(Dockyard.Engine.Transport.DockerEndpoint.Parse("npipe:////./pipe/docker_engine"));
            typeof(DockerClient).GetProperty(nameof(DockerClient.OsType))!.SetValue(windowsClient, "windows");
            var linuxClient = new DockerClient(Dockyard.Engine.Transport.DockerEndpoint.Parse("unix:///nonexistent.sock"));
            var client = typeof(Dockyard.Dashboard.Store.EngineSession).GetField("client", any)!;
            var context = typeof(Dockyard.Dashboard.Store.EngineSession).GetProperty(nameof(Dockyard.Dashboard.Store.EngineSession.ContextName))!;
            var raised = new List<string?>();
            shell.Clusters.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

            client.SetValue(shell.Session, windowsClient);
            context.SetValue(shell.Session, "win");
            Assert.False(shell.Clusters.MissingKind);
            Assert.Contains(nameof(ClustersViewModel.MissingKind), raised);

            raised.Clear();
            client.SetValue(shell.Session, linuxClient);
            context.SetValue(shell.Session, "linux");
            Assert.True(shell.Clusters.MissingKind);
            Assert.Contains(nameof(ClustersViewModel.MissingKind), raised);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Background_duties_report_warnings_to_the_activity_and_errors_as_errors()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FacadeWiringTests).Assembly);
        await session.Dispatch(() =>
        {
            var shell = new ShellViewModel(new RecordingSetup());
            shell.OnDuty(new SetupProgress("Looking for updates failed: offline", SetupProgressKind.Warning));
            shell.OnDuty(new SetupProgress("The certificate could not be renewed", SetupProgressKind.Error));
            Assert.Contains(shell.Activity.Lines, l => l.Text == "Looking for updates failed: offline");
            Assert.Equal(["The certificate could not be renewed"], shell.Toasts.Where(t => t.IsError).Select(t => t.Message));
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_dashboard_opened_again_after_a_step_it_handed_over_shows_what_that_step_did_once()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FacadeWiringTests).Assembly);
        await session.Dispatch(() =>
        {
            var setup = new RecordingSetup { HandedOver = new HandedOverResult(true, "Updated Dashboard", DateTimeOffset.UtcNow) };
            var shell = new ShellViewModel(setup);
            shell.ShowHandedOver();
            shell.ShowHandedOver();
            Assert.Equal([("Updated Dashboard", false)], shell.Toasts.Select(t => (t.Message, t.IsError)));

            setup.HandedOver = new HandedOverResult(false, "The download failed", DateTimeOffset.UtcNow);
            shell.ShowHandedOver();
            Assert.Equal(("The download failed", true), (shell.Toasts[^1].Message, shell.Toasts[^1].IsError));
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Cluster_service_errors_are_said_once_and_not_under_each_cluster()
    {
        var report = new ClusterServicesStatus(
            [new ClusterStatus("dev", [], [], [], null), new ClusterStatus("test", [], [], [], "test's forwarder failed")],
            ["the cloud provider is not running"]);
        Assert.Equal("Load balancers for kind: the cloud provider is not running", LoadBalancers.ServiceErrors(report));
        Assert.Equal("", LoadBalancers.Notes(report.Clusters[0]));
        Assert.Equal("Load balancers for kind: test's forwarder failed", LoadBalancers.Notes(report.Clusters[1]));
        Assert.Equal("Load balancers for kind: the cloud provider is not running", LoadBalancers.ServiceErrors(new ClusterServicesStatus([], ["the cloud provider is not running"])));
    }
}

public sealed class ToastAndEngineDownTests
{
    [Fact]
    public async Task Failures_stay_until_dismissed_with_the_oldest_giving_way_and_point_to_the_activity()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ToastAndEngineDownTests).Assembly);
        await session.Dispatch(() =>
        {
            var shell = new ShellViewModel(new RecordingSetup());
            foreach (var n in Enumerable.Range(1, 4)) shell.ShowError($"failure {n}");
            Assert.Equal(["failure 2", "failure 3", "failure 4"], shell.Toasts.Select(t => t.Message));

            shell.ShowActivityCommand.Execute(null);
            Assert.True(shell.Activity.IsOpen);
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
            var shell = new ShellViewModel(new RecordingSetup());
            shell.Activity.Note("the activity");
            foreach (var name in new[] { "web-1", "worker-1" })
                shell.Logs.Tabs.Add(new LogTab(name, name, new Dockyard.Dashboard.Features.Containers.LogsViewModel(), null));
            shell.Logs.Selected = shell.Logs.Tabs[^1];
            if (sideBySide)
            {
                shell.Logs.Tabs[0].IsShown = false;
                shell.Logs.SideBySide = true;
            }
            shell.Activity.IsOpen = true;
            var window = new MainWindow(WindowChrome.For(Dockyard.Dashboard.Features.Resources.HostOs.Windows)) { DataContext = shell, Width = 1200, Height = 800 };
            window.Show();
            Render();
            Assert.False(ActivityShown(window));

            shell.Activity.IsOpen = false;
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
            var shell = new ShellViewModel(new RecordingSetup());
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
