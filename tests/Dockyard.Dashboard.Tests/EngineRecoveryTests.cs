using System.Reflection;
using Avalonia.Threading;
using Dockyard.Core;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Hosts;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Tests;

// #432: dockyard-host starts a Linux engine that stopped by itself again; the dashboard says so while it does, and logs how
// it ended.
[Trait("Kind", "Unit")]
[Trait("Component", "EngineMenu")]
public sealed class EngineRecoveryTests
{
    static readonly EngineStatus Running = new(true, "28.5.1", "linux/amd64", 7, 3);
    static readonly EngineStatus Stopped = new(false, null, null, null, null);

    static void Become(ShellViewModel shell, SessionState state) =>
        typeof(EngineSession).GetProperty(nameof(EngineSession.State))!.SetValue(shell.Session, state);

    static EngineLine Linux(ShellViewModel shell) => shell.Engine.Lines.Single(l => l.Engine == EngineId.Linux);

    static async Task WaitFor(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(done());
    }

    [Fact]
    public Task An_engine_that_stopped_by_itself_shows_dockyard_host_giving_up_and_logs_it_once_then_logs_its_restart() => HeadlessUi.Run(async () =>
    {
        var setup = new RecordingSetup { Engines = [EngineId.Linux] };
        setup.Statuses[EngineId.Linux] = Running;
        var shell = TestShell.New(setup, host: HostOs.Windows);
        typeof(EngineSession).GetProperty(nameof(EngineSession.ContextName), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(shell.Session, EngineIds.Context(EngineId.Linux) ?? "default");
        Become(shell, SessionState.Connected);
        await shell.Engine.Refresh();

        var gaveUp = new EngineRecovery(RecoveryState.GaveUp, "The Linux engine stopped without being asked and did not start again after 3 tries: no distro");
        setup.Statuses[EngineId.Linux] = Stopped with { Recovery = gaveUp };
        Become(shell, SessionState.Reconnecting);
        await WaitFor(() => Linux(shell).Recovery is not null);

        Assert.Equal(EngineRun.Stopped, shell.Engine.ActiveRun);
        Assert.Equal("Stopped by itself · did not start again", Linux(shell).StateText);
        Assert.StartsWith(gaveUp.Text + ".", shell.Engine.DownText);
        Become(shell, SessionState.Unavailable);
        await shell.Engine.Refresh();
        Assert.Single(shell.Notices.Activity.Lines, l => l.Text == gaveUp.Text && l.Kind == ActivityKind.Error);

        var restarted = new EngineRecovery(RecoveryState.Restarted, "The Linux engine stopped without being asked at 11:56; Dockyard started it again");
        setup.Statuses[EngineId.Linux] = Running with { Recovery = restarted };
        Become(shell, SessionState.Connected);
        await WaitFor(() => shell.Notices.Activity.Lines.Any(l => l.Text == restarted.Text));

        Assert.Null(Linux(shell).Recovery);
        Assert.Equal(EngineRun.Running, shell.Engine.ActiveRun);
        Assert.Equal(ActivityKind.Info, shell.Notices.Activity.Lines.Single(l => l.Text == restarted.Text).Kind);
    });
}
