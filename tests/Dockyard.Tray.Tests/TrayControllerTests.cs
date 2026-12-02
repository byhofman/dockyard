using Dockyard.Core;
using Dockyard.Shared;
using Dockyard.Setup;
using Dockyard.Setup.Tests;

namespace Dockyard.Tray.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Tray")]
public sealed class TrayControllerTests : IAsyncDisposable
{
    readonly TempSettings settings = new();
    readonly Dockyard.Core.ErrorLog errors = new(Path.Combine(Path.GetTempPath(), $"dockyard-tray-errors-{Guid.NewGuid():N}.log"));
    readonly List<TrayController> made = [];

    // A controller's background work, such as the container list a refresh starts, can still be writing to the log.
    public async ValueTask DisposeAsync()
    {
        foreach (var controller in made) await controller.Settled();
        settings.Dispose();
        File.Delete(errors.File);
    }

    TrayController Made(TrayController controller)
    {
        made.Add(controller);
        return controller;
    }

    TrayController Controller(FakeHost host, Action? quit = null, Func<DashboardCommand, bool>? send = null) =>
        Made(new(Facade.For(host, settings), quit ?? (() => { }), send ?? (_ => true), errors: errors));

    [Fact]
    public async Task A_shell_item_opens_a_terminal_running_dockyard_ctx_for_that_context()
    {
        var kubeconfig = Path.Combine(Path.GetTempPath(), $"dockyard-tray-kube-{Guid.NewGuid():N}");
        File.WriteAllText(kubeconfig, "apiVersion: v1\nkind: Config\ncontexts:\n- name: dev\n  context:\n    cluster: dev\n");
        try
        {
            List<Dockyard.Core.ShellTerminal.Command> opened = [];
            var controller = Made(new TrayController(Facade.For(new FakeHost { Installed = true }, settings, [kubeconfig]), () => { }, _ => true, opened.Add, onPath: _ => true, errors: errors));

            await controller.Refresh();
            controller.Menu.Visible.Single(i => i.Header == "Open a shell on…").Items.Single().Click!();

            var command = Assert.Single(opened);
            Assert.Contains("dockyard ctx", command.File + " " + string.Join(" ", command.Args));
            Assert.Contains("dev", string.Join(" ", command.Args));
        }
        finally { File.Delete(kubeconfig); }
    }

    [Fact]
    public void Opened_without_a_dashboard_shows_dockyard_help_in_a_terminal()
    {
        List<Dockyard.Core.ShellTerminal.Command> opened = [];
        var controller = Made(new TrayController(Facade.For(new FakeHost { Installed = true }, settings), () => { }, _ => false, opened.Add, onPath: _ => true, errors: errors));

        controller.Opened();

        Assert.Equal(Dockyard.Core.ShellTerminal.Running(["--help"], Dockyard.Core.ShellTerminal.ThisSystem, _ => true), Assert.Single(opened), CommandComparer.Instance);
    }

    [Fact]
    public void Opened_with_a_dashboard_shows_it_and_opens_no_terminal()
    {
        var exe = Path.GetTempFileName();
        try
        {
            List<string> sent = [];
            List<Dockyard.Core.ShellTerminal.Command> opened = [];
            var controller = Made(new TrayController(Facade.For(new FakeHost { Installed = true, Dashboard = true, DashboardExe = exe }, settings), () => { }, line => { sent.Add(line.ToWire()); return true; }, opened.Add, onPath: _ => true, errors: errors));

            controller.Opened();

            Assert.Equal(["show"], sent);
            Assert.Empty(opened);
        }
        finally { File.Delete(exe); }
    }

    sealed class CommandComparer : IEqualityComparer<Dockyard.Core.ShellTerminal.Command>
    {
        public static readonly CommandComparer Instance = new();
        public bool Equals(Dockyard.Core.ShellTerminal.Command? a, Dockyard.Core.ShellTerminal.Command? b) =>
            a?.File == b?.File && (a?.Args ?? []).SequenceEqual(b?.Args ?? []);
        public int GetHashCode(Dockyard.Core.ShellTerminal.Command c) => c.File.GetHashCode();
    }

    [Fact]
    public void Quit_tells_the_dashboard_to_quit_and_then_quits_the_tray()
    {
        List<string> events = [];
        var controller = Controller(new FakeHost { Installed = true }, quit: () => events.Add("tray quit"), send: line => { events.Add("sent " + line.ToWire()); return true; });

        controller.Menu.Visible.Single(i => i.Header == "Quit").Click!();

        Assert.Equal(["sent quit", "tray quit"], events);
    }

    [Fact]
    public async Task A_refresh_that_fails_keeps_the_tray_alive_and_the_next_one_works()
    {
        var failing = true;
        var host = new FakeHost { Installed = true, Running = _ => failing ? throw new DivideByZeroException("boom") : Task.FromResult(true) };
        var controller = Controller(host);
        var changes = 0;
        controller.Changed += () => changes++;

        await controller.Refresh();
        Assert.Equal(0, changes);

        await controller.Refresh();
        failing = false;
        await controller.Refresh();
        Assert.Equal(1, changes);
        Assert.Equal(TrayLevel.Running, controller.Menu.Icon.Level);
        await controller.Settled();
        var log = File.ReadAllText(errors.File);
        Assert.Equal(1, Count(log, "System.DivideByZeroException: boom"));
        Assert.Contains("   at ", log);
        Assert.Contains("Refreshing the menu: works again", log);
    }

    [Fact]
    public async Task Containers_that_cannot_be_listed_are_written_to_the_log_once()
    {
        var host = new FakeHost { Installed = true, Running = _ => Task.FromResult(true), EngineTable = [new(EngineId.Linux, "Linux", "Linux containers", "", "ctx", "tcp://127.0.0.1:1")] };
        var controller = Controller(host);

        for (var i = 0; i < 3; i++)
        {
            await controller.Refresh();
            await controller.Settled();
        }

        var log = File.ReadAllText(errors.File);
        Assert.Equal(1, Count(log, "Listing containers: "));
        Assert.DoesNotContain(controller.Menu.Visible, i => i.Header == "Containers");
    }

    static int Count(string text, string part) => (text.Length - text.Replace(part, "").Length) / part.Length;

    [Fact]
    public async Task The_update_arrow_follows_what_any_app_found_and_updated()
    {
        var host = new FakeHost { Installed = true, Newest = new Version(2, 0, 0) };
        var controller = Controller(host);
        var elsewhere = Facade.For(host, settings);

        await elsewhere.ComponentsAsync(TestContext.Current.CancellationToken);
        await controller.Refresh();
        Assert.True(controller.Menu.Icon.Update);

        // The dashboard or the CLI updated everything meanwhile.
        await elsewhere.Update([.. elsewhere.KnownUpdates()!], new Progress<SetupProgress>());
        await controller.Refresh();
        Assert.False(controller.Menu.Icon.Update);
    }

    [Fact]
    public async Task A_duty_s_failure_while_the_engine_was_down_goes_once_it_runs()
    {
        var running = false;
        var host = new FakeHost { Installed = true, Running = _ => Task.FromResult(running) };
        var controller = Controller(host);
        await controller.Refresh();

        controller.Report(new SetupProgress("The engine did not start at logon", SetupProgressKind.Error));
        await controller.Refresh();
        Assert.Contains("did not start at logon", controller.Menu.Tooltip);

        running = true;
        await controller.Refresh();
        Assert.DoesNotContain("did not start at logon", controller.Menu.Tooltip);

        controller.Report(new SetupProgress("Could not check for updates", SetupProgressKind.Error));
        await controller.Refresh();
        Assert.Contains("Could not check for updates", controller.Menu.Tooltip);
    }

    // #432: what dockyard-host does about an engine that stopped by itself shows while it is down, and not once it runs.
    [Fact]
    public async Task An_engine_dockyard_host_is_starting_again_says_so_until_it_runs()
    {
        var running = false;
        var host = new FakeHost
        {
            Installed = true,
            Running = _ => Task.FromResult(running),
            Recovered = new(RecoveryState.Starting, "The Linux engine stopped without being asked; starting it again (try 1 of 3)"),
        };
        var controller = Controller(host);

        await controller.Refresh();
        Assert.Contains("starting it again (try 1 of 3)", controller.Menu.Tooltip);

        running = true;
        host.Recovered = host.Recovered with { State = RecoveryState.Restarted, Text = "The Linux engine stopped without being asked at 11:56; Dockyard started it again" };
        await controller.Refresh();
        Assert.DoesNotContain("stopped without being asked", controller.Menu.Tooltip);
    }

    [Fact]
    public async Task Settled_waits_for_the_container_list_a_refresh_started_and_its_line_in_the_log()
    {
        var controller = Controller(new FakeHost { Installed = true, Running = _ => Task.FromResult(true) });

        await controller.Refresh();
        await controller.Settled();

        Assert.Contains("Listing containers", File.ReadAllText(errors.File));
    }

    [Fact]
    public async Task A_failed_start_says_so_in_the_menu_and_Try_again_runs_it_again()
    {
        var starts = 0;
        var host = new FakeHost { Installed = true, StartedEngine = _ => { if (++starts == 1) throw new IOException("the VM did not boot"); } };
        var controller = Controller(host);
        await controller.Refresh();

        controller.Menu.Visible.Single(i => i.Header == "Start engine").Click!();
        await WaitFor(() => controller.Menu.Visible.Any(i => i.Header == "Try again"));
        Assert.Contains(controller.Menu.Visible, i => i.Header.Contains("failed: the VM did not boot", StringComparison.Ordinal));

        controller.Menu.Visible.Single(i => i.Header == "Try again").Click!();
        await WaitFor(() => starts == 2 && controller.Menu.Visible.All(i => i.Header != "Try again"));
        Assert.DoesNotContain(controller.Menu.Visible, i => i.Header.Contains("did not boot", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_start_that_fails_on_a_bug_says_so_in_words_and_keeps_the_trace_in_the_tray_s_log()
    {
        var host = new FakeHost { Installed = true, StartedEngine = _ => throw new InvalidCastException("Unable to cast object of type 'A' to type 'B'.") };
        var controller = Controller(host);
        await controller.Refresh();

        controller.Menu.Visible.Single(i => i.Header == "Start engine").Click!();
        await WaitFor(() => controller.Menu.Visible.Any(i => i.Header == "Try again"));

        Assert.DoesNotContain(controller.Menu.Visible, i => i.Header.Contains("Unable to cast", StringComparison.Ordinal));
        Assert.Contains(controller.Menu.Visible, i => i.Header.Contains("failed: Something went wrong inside Dockyard", StringComparison.Ordinal));
        Assert.Contains($"The details are in {errors.File}.", controller.Menu.Tooltip);
        await controller.Settled();
        Assert.Contains("System.InvalidCastException: Unable to cast", File.ReadAllText(errors.File));
    }

    [Fact]
    public void Update_without_a_dashboard_runs_dockyard_update_in_a_terminal()
    {
        List<Dockyard.Core.ShellTerminal.Command> opened = [];
        var controller = Made(new TrayController(Facade.For(new FakeHost { Installed = true }, settings), () => { }, _ => false, opened.Add, onPath: _ => true, errors: errors));

        controller.Update();

        Assert.Equal(Dockyard.Core.ShellTerminal.Running(["update"], Dockyard.Core.ShellTerminal.ThisSystem, _ => true), Assert.Single(opened), CommandComparer.Instance);
    }

    [Fact]
    public void Update_with_a_dashboard_opens_its_updates()
    {
        var exe = Path.GetTempFileName();
        try
        {
            List<string> sent = [];
            var controller = Made(new TrayController(Facade.For(new FakeHost { Installed = true, Dashboard = true, DashboardExe = exe }, settings), () => { }, line => { sent.Add(line.ToWire()); return true; }, errors: errors));

            controller.Update();

            Assert.Equal(["show tools"], sent);
        }
        finally { File.Delete(exe); }
    }

    static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(condition());
    }
}
