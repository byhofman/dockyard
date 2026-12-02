using Dockyard.Core;
using Dockyard.Hosts;
using Dockyard.Shared;

namespace Dockyard.Setup.Tests;

// #404: an update that replaces the dockyard command or the dashboard has the new copy put its engine part in place.
[Trait("Kind", "Unit")]
[Trait("Component", "GuestStep")]
public sealed class GuestStepTests
{
    const string Cli = "/opt/dockyard/dockyard";
    const string Dashboard = "/opt/dockyard-dashboard/dockyard-dashboard";

    [Fact]
    public void The_new_copies_of_the_command_and_the_dashboard_run_it_in_the_order_they_were_updated()
    {
        Assert.Equal([Cli, Dashboard], GuestStep.Copies([Component.Tray, Component.Dashboard, Component.DockyardCli], Cli, Dashboard, _ => true));
        Assert.Equal([Dashboard], GuestStep.Copies([Component.Dashboard], Cli, Dashboard, _ => true));
    }

    [Fact]
    public void An_update_of_anything_else_or_of_a_copy_that_is_not_there_runs_nothing()
    {
        Assert.Empty(GuestStep.Copies([Component.Tray, Component.Kubectl, Component.LinuxEngine], Cli, Dashboard, _ => true));
        Assert.Empty(GuestStep.Copies([Component.Dashboard], Cli, null, _ => true));
        Assert.Equal([Cli], GuestStep.Copies([Component.DockyardCli, Component.Dashboard], Cli, Dashboard, path => path == Cli));
    }

    [Fact]
    public async Task Each_new_copy_runs_the_step_and_what_it_says_is_shown()
    {
        var runner = new FakeRunner().Returns("Linux engine: Dockyard's part is up to date\n").Returns("");
        List<string> log = [];

        await GuestStep.Run(runner, [Cli, Dashboard], log.Add);

        Assert.Equal([$"{Cli} --guest-step", $"{Dashboard} --guest-step"], runner.Commands);
        Assert.Equal(["Linux engine: Dockyard's part is up to date"], log);
    }

    [Fact]
    public async Task A_step_that_fails_is_said_and_leaves_the_update_standing()
    {
        var runner = new FakeRunner();
        runner.Returns("", exitCode: 1);
        List<string> log = [];

        await GuestStep.Run(runner, [Cli], log.Add);

        Assert.Equal(["The engine keeps Dockyard's previous part (dockyard exited with 1); dockyard setup puts the new one in place"], log);
    }

    [Fact]
    public void Both_apps_take_the_step_as_a_worker_on_every_system()
    {
        Assert.True(DockyardSetup.IsWorker(["--guest-step"]));
        Assert.False(DockyardSetup.IsWorker(["--guest-step", "--silent"]));
        Assert.False(DockyardSetup.IsWorker(["setup"]));
    }

    [Fact]
    public void The_worker_applies_the_hosts_engine_part_and_prints_what_it_did()
    {
        var host = new FakeHost();
        var output = new StringWriter();
        var error = new StringWriter();

        var code = DockyardSetup.RunGuestStep(host, output, error, new ErrorLog(Path.Combine(Path.GetTempPath(), $"dy-guest-{Guid.NewGuid():N}.log")));

        Assert.Equal(DockyardSetup.Ok, code);
        Assert.Equal(["guest"], host.Calls);
        Assert.Equal("Linux engine: Dockyard's part is up to date", output.ToString().Trim());
        Assert.Empty(error.ToString());
    }

    [Fact]
    public void A_worker_that_fails_says_why_and_exits_with_failed()
    {
        var file = Path.Combine(Path.GetTempPath(), $"dy-guest-{Guid.NewGuid():N}.log");
        var host = new FakeHost { GuestFailure = new InvalidOperationException("The Linux engine did not stop to restart") };
        var error = new StringWriter();
        try
        {
            var code = DockyardSetup.RunGuestStep(host, new StringWriter(), error, new ErrorLog(file));

            Assert.Equal(DockyardSetup.Failed, code);
            Assert.Contains("The Linux engine did not stop to restart", error.ToString());
        }
        finally { File.Delete(file); }
    }

    // A Mac's bundle is swapped in after the app that downloaded it exits; the new bundle's dashboard then takes the step.
    [Fact]
    public void The_mac_swap_runs_the_new_bundles_step_before_it_opens_it()
    {
        var script = MacScripts.SwapScript(4242, "/tmp/u/Dockyard.app", "/Users/me/Applications/Dockyard.app", _ => false);
        var step = script.IndexOf("'/Users/me/Applications/Dockyard.app/Contents/MacOS/Dockyard Dashboard' --guest-step", StringComparison.Ordinal);
        Assert.True(step > script.IndexOf("mv '/tmp/u/Dockyard.app'", StringComparison.Ordinal));
        Assert.True(step < script.IndexOf("open ", StringComparison.Ordinal));
    }
}
