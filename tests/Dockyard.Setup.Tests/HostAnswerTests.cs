using Dockyard.Core;
using Dockyard.Hosts;
using Dockyard.Shared;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Kind", "Integration")]
[Trait("Component", "Pipes")]
[Trait("Component", "Hosts.Windows")]
public sealed class HostAnswerTests
{
    [Theory]
    [InlineData("ok", null)]
    [InlineData(null, "dockyard-host did not answer")]
    [InlineData("error dockerd is still running", "dockerd is still running")]
    [InlineData("stopped", "stopped")]
    public void A_request_that_answers_ok_fails_with_what_dockyard_host_said(string? answer, string? failure)
    {
        Assert.Equal(failure, HostPipe.Failure(answer));
    }

    static async Task<(string Name, CancellationTokenSource Stop)> Serve(string answer)
    {
        var name = $"dockyard-host-test-{Guid.NewGuid():N}";
        var stop = new CancellationTokenSource();
        _ = HostPipe.Serve(_ => Task.FromResult(answer), stop.Token, name);
        for (var i = 0; i < 50 && !HostPipe.Listens(name); i++) await Task.Delay(20);
        return (name, stop);
    }

    [Fact]
    public async Task Stopping_the_linux_engine_reports_what_dockyard_host_answered()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (name, stop) = await Serve("error dockerd is still running");
        using (stop)
        {
            var engine = new WslEngine(new WslDistro(ProcessRunner.Instance), new PinnedDownloads(Downloads.NewClient()), name);
            var e = await Assert.ThrowsAsync<InvalidOperationException>(engine.Stop);
            Assert.Equal("The Linux engine did not stop: dockerd is still running", e.Message);
            stop.Cancel();
        }
    }

    [Fact]
    public async Task Stopping_the_linux_engine_succeeds_on_ok_and_without_dockyard_host()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (name, stop) = await Serve(HostPipe.Ok);
        using (stop)
        {
            await new WslEngine(new WslDistro(ProcessRunner.Instance), new PinnedDownloads(Downloads.NewClient()), name).Stop();
            stop.Cancel();
        }
        await new WslEngine(new WslDistro(ProcessRunner.Instance), new PinnedDownloads(Downloads.NewClient()), $"dockyard-host-test-{Guid.NewGuid():N}").Stop();
    }

    [Theory]
    [InlineData(true, "Container domains are off: no relay")]
    [InlineData(false, "Container domains may still answer on 127.77.0.1: no relay")]
    public async Task Switching_container_domains_reports_what_dockyard_host_answered(bool on, string message)
    {
        if (!OperatingSystem.IsWindows()) return;
        var (name, stop) = await Serve("error no relay");
        using (stop)
        {
            var switching = on ? WindowsTrayServices.StartDomainRelay(name) : WindowsTrayServices.StopDomainRelay(name);
            var e = await Assert.ThrowsAsync<InvalidOperationException>(() => switching);
            Assert.Equal(message, e.Message);
            stop.Cancel();
        }
    }

    [Fact]
    public async Task Switching_container_domains_succeeds_on_ok()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (name, stop) = await Serve(HostPipe.Ok);
        using (stop)
        {
            await WindowsTrayServices.StartDomainRelay(name);
            await WindowsTrayServices.StopDomainRelay(name);
            stop.Cancel();
        }
    }

    [Fact]
    public void Requests_stay_as_they_are_on_the_wire_and_parse_back()
    {
        Assert.Equal(["status", "attach", "start", "stop", "domains on", "domains off", "recovery"], Enum.GetValues<HostRequest>().Select(HostPipe.Wire));
        Assert.All(Enum.GetValues<HostRequest>(), r => Assert.Equal(r, HostPipe.Parse(HostPipe.Wire(r))));
        Assert.Null(HostPipe.Parse("reboot"));
        Assert.Equal("no relay", HostPipe.Failure(HostPipe.Error("no relay")));
    }

    [Fact]
    public async Task A_request_dockyard_host_does_not_know_is_answered_with_an_error()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (name, stop) = await Serve(HostPipe.Ok);
        using (stop)
        {
            await using var pipe = new System.IO.Pipes.NamedPipeClientStream(".", name, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
            await pipe.ConnectAsync(5000, TestContext.Current.CancellationToken);
            using var reader = new StreamReader(pipe);
            await using var writer = new StreamWriter(pipe) { AutoFlush = true };
            await writer.WriteLineAsync("reboot");
            Assert.Equal("unknown request reboot", HostPipe.Failure(await reader.ReadLineAsync(TestContext.Current.CancellationToken)));
            stop.Cancel();
        }
    }
}
