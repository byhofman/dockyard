using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

public sealed class InstallerTests : IDisposable
{
    readonly List<string> output = [];
    readonly List<string> errors = [];
    readonly TempSettings settings = new();

    public void Dispose() => settings.Dispose();

    static SetupRequest Silent(IReadOnlyList<string>? with = null, IReadOnlyList<string>? without = null, bool start = true, bool resume = false) =>
        new(with ?? [], without ?? [], null, TrustHttps: false, KubectlShell: false, Silent: true, resume) { Start = start };

    static readonly string[] Dashboard = ["dashboard"];

    async Task<int> Run(FakeHost host, SetupRequest request)
    {
        var progress = new ProgressLines();
        var code = await Facade.For(host, settings).Setup(request, progress, CancellationToken.None);
        output.AddRange(progress.All.Where(p => p.Kind != SetupProgressKind.Error).Select(p => p.Line));
        errors.AddRange(progress.All.Where(p => p.Kind == SetupProgressKind.Error).Select(p => p.Line));
        return code;
    }

    [Fact]
    public async Task Fresh_silent_install_gets_the_dashboard_and_starts()
    {
        var host = new FakeHost();
        Assert.Equal(0, await Run(host, Silent()));
        Assert.Equal(["install dashboard=True silent=True", "start"], host.Calls);
    }

    [Fact]
    public async Task No_dashboard_and_no_start_are_honoured()
    {
        var host = new FakeHost();
        Assert.Equal(0, await Run(host, Silent(without: Dashboard, start: false)));
        Assert.Equal(["install dashboard=False silent=True"], host.Calls);
        Assert.False(host.Dashboard);
    }

    [Fact]
    public async Task Rerun_over_an_install_without_the_dashboard_leaves_it_out()
    {
        var host = new FakeHost { Installed = true, Dashboard = false };
        Assert.Equal(0, await Run(host, Silent(start: false)));
        Assert.Equal(["install dashboard=False silent=True"], host.Calls);
        Assert.DoesNotContain(host.Calls, c => c.StartsWith("uninstall", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Rerun_over_an_install_with_the_dashboard_keeps_it()
    {
        var host = new FakeHost { Installed = true, Dashboard = true };
        Assert.Equal(0, await Run(host, Silent(start: false)));
        Assert.True(host.Dashboard);
    }

    [Fact]
    public async Task A_skipped_dashboard_can_be_added_and_removed_again_silently()
    {
        var host = new FakeHost { Installed = true, Dashboard = false };
        Assert.Equal(0, await Run(host, Silent(with: Dashboard, start: false)));
        Assert.True(host.Dashboard);
        Assert.Equal(0, await Run(host, Silent(without: Dashboard, start: false)));
        Assert.False(host.Dashboard);
    }

    [Fact]
    public async Task Failure_exits_non_zero_with_the_reason()
    {
        var host = new FakeHost { Failure = new InvalidOperationException("Administrator approval was declined") };
        Assert.Equal(DockyardSetup.Failed, await Run(host, Silent()));
        Assert.Equal(["Administrator approval was declined"], errors);
        Assert.DoesNotContain("start", host.Calls);
    }

    [Fact]
    public async Task A_failure_nobody_expected_says_where_its_trace_is_and_never_its_own_text()
    {
        var host = new FakeHost { Failure = new NullReferenceException("Object reference not set to an instance of an object.") };

        Assert.Equal(DockyardSetup.Failed, await Run(host, Silent()));

        var log = Path.Combine(Path.GetDirectoryName(settings.File)!, "setup-errors.log");
        Assert.Equal([$"Something went wrong inside Dockyard. The details are in {log}."], errors);
        var text = File.ReadAllText(log);
        Assert.Contains("setup (", text);
        Assert.Contains("System.NullReferenceException", text);
        Assert.Contains("   at ", text);
    }

    [Fact]
    public async Task A_check_that_fails_shows_words_and_keeps_the_trace()
    {
        var host = new FakeHost { Installed = true, LatestFailure = new HttpRequestException("An error occurred while sending the request.", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound)) };

        var checks = await Facade.For(host, settings).CheckUpdates(null, CancellationToken.None);

        Assert.All(checks, c => Assert.Equal("The name could not be found. Check the network connection.", c.Error));
        Assert.Contains("System.Net.Http.HttpRequestException", File.ReadAllText(Path.Combine(Path.GetDirectoryName(settings.File)!, "setup-errors.log")));
    }

    [Fact]
    public async Task A_dashboard_that_did_not_arrive_is_a_failure()
    {
        var host = new FakeHost { IgnoresDashboard = true };
        Assert.Equal(DockyardSetup.Failed, await Run(host, Silent(with: Dashboard)));
        Assert.Contains("dashboard", errors[0]);
    }

    [Fact]
    public async Task A_needed_reboot_is_its_own_exit_code_and_does_not_start_the_app()
    {
        var host = new FakeHost { RebootNeeded = true };
        Assert.Equal(DockyardSetup.RebootRequired, await Run(host, Silent()));
        Assert.DoesNotContain("start", host.Calls);
    }

    [Fact]
    public async Task Resume_finishes_without_installing_again()
    {
        var host = new FakeHost { Installed = true, Dashboard = true };
        Assert.Equal(0, await Run(host, Silent(resume: true)));
        Assert.Equal(["resume", "start"], host.Calls);
    }

    [Fact]
    public async Task Uninstall_keeps_data_unless_asked()
    {
        var host = new FakeHost { Installed = true };
        await Facade.For(host, settings).Uninstall(false, new ProgressLines(), silent: true);
        Assert.Equal(["uninstall data=False"], host.Calls);
    }

    [Fact]
    public async Task A_check_records_what_has_an_update_beside_the_settings_and_an_update_takes_it_off()
    {
        var host = new FakeHost { Installed = true, Newest = new Version(2, 0, 0) };
        var setup = Facade.For(host, settings);
        Assert.Null(setup.KnownUpdates());

        await setup.ComponentsAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["Dashboard", "DockyardCli", "Tray"], setup.KnownUpdates()!.Order());
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(settings.File)!, "updates.json")));

        await setup.Update(["Tray"], new ProgressLines());
        Assert.Equal(["Dashboard", "DockyardCli"], setup.KnownUpdates()!.Order());

        host.Newest = new Version(1, 0, 0);
        await setup.ComponentsAsync(TestContext.Current.CancellationToken);
        Assert.Empty(setup.KnownUpdates()!);
    }

    [Fact]
    public async Task Uninstall_keeps_what_was_named_by_id_flag_or_required_flag_and_only_what_can_stay()
    {
        var host = new FakeHost
        {
            Installed = true,
            Components = [new(Component.DockyardCli, "Dockyard CLI"), new(Component.DockerCli, "Docker CLI", RequiredFlag: "docker-cli"), new(Component.LinuxEngine, "Linux engine", Flag: "linux-engine"),
                new(Component.Kind, "kind", Flag: "kind"), new(Component.Tray, "Dockyard tray", Flag: "tray")],
            KeepableOnUninstall = [Component.DockerCli, Component.LinuxEngine, Component.Kind],
        };
        var setup = Facade.For(host, settings);

        await setup.Uninstall(false, new ProgressLines(), silent: true, keep: ["docker-cli", "linux-engine", "Kind", "kind"]);
        Assert.Equal(["uninstall data=False keep=DockerCli,LinuxEngine,Kind"], host.Calls);

        var refused = await Assert.ThrowsAsync<ArgumentException>(() => setup.Uninstall(false, new ProgressLines(), silent: true, keep: ["tray"]));
        Assert.Contains("docker-cli, linux-engine, kind", refused.Message);
        Assert.Single(host.Calls);
    }
}
