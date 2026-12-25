using System.IO.Pipes;
using Dockyard.Shared;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Integration")]
[Trait("Component", "Pipes")]
public class HostPipeTests
{
    [Fact]
    public async Task Clients_that_open_the_name_and_leave_do_not_end_the_server()
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = $"dockyard-host-test-{Guid.NewGuid():N}";
        using var stop = new CancellationTokenSource();
        var serving = HostPipe.Serve(request => Task.FromResult("echo " + HostPipe.Wire(request)), stop.Token, name);

        for (var i = 0; i < 50; i++)
        {
            try
            {
                using var leaving = new NamedPipeClientStream(".", name, PipeDirection.InOut);
                leaving.Connect(200);
            }
            catch (TimeoutException) { }
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
        await pipe.ConnectAsync(5000, TestContext.Current.CancellationToken);
        using var reader = new StreamReader(pipe);
        await using var writer = new StreamWriter(pipe) { AutoFlush = true };
        await writer.WriteLineAsync("status");
        Assert.Equal("echo status", await reader.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.False(serving.IsFaulted);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serving);
    }

    [Fact]
    public async Task Ask_reaches_this_users_server()
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = $"dockyard-host-test-{Guid.NewGuid():N}";
        using var stop = new CancellationTokenSource();
        var serving = HostPipe.Serve(request => Task.FromResult("echo " + HostPipe.Wire(request)), stop.Token, name);
        for (var i = 0; i < 50 && !LocalPipe.Exists(name); i++) await Task.Delay(20, TestContext.Current.CancellationToken);

        for (var i = 0; i < 20; i++)
        {
            Assert.True(LocalPipe.Exists(name));
            Assert.Equal("echo status", await HostPipe.Ask(HostRequest.Status, TimeSpan.FromSeconds(5), name));
        }

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serving);
    }

    // Several apps ask dockyard-host at once, as the tray, the dashboard and a command can: every ask is answered, and
    // the name never disappears between them.
    [Fact]
    public async Task Concurrent_asks_are_all_answered_and_the_pipe_is_always_there()
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = $"dockyard-host-test-{Guid.NewGuid():N}";
        using var stop = new CancellationTokenSource();
        var serving = HostPipe.Serve(request => Task.FromResult("echo " + HostPipe.Wire(request)), stop.Token, name);
        for (var i = 0; i < 50 && !LocalPipe.Exists(name); i++) await Task.Delay(20, TestContext.Current.CancellationToken);

        var missing = 0;
        using var done = new CancellationTokenSource();
        var watching = Task.Run(async () =>
        {
            while (!done.IsCancellationRequested)
            {
                if (!LocalPipe.Exists(name)) Interlocked.Increment(ref missing);
                await Task.Yield();
            }
        }, TestContext.Current.CancellationToken);
        var answers = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(async () =>
        {
            List<string?> got = [];
            for (var i = 0; i < 25; i++) got.Add(await HostPipe.Ask(HostRequest.Status, TimeSpan.FromSeconds(10), name));
            return got;
        })));
        done.Cancel();
        await watching;

        Assert.All(answers.SelectMany(a => a), a => Assert.Equal("echo status", a));
        Assert.Equal(0, missing);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serving);
    }
}
