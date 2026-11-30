using System.IO.Pipes;
using Dockyard.Shared;

namespace Dockyard.Setup.Tests;

public class HostPipeTests
{
    [Fact]
    public async Task Clients_that_open_the_name_and_leave_do_not_end_the_server()
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = $"dockyard-host-test-{Guid.NewGuid():N}";
        using var stop = new CancellationTokenSource();
        var serving = HostPipe.Serve(request => Task.FromResult("echo " + request), stop.Token, name);

        for (var i = 0; i < 50; i++)
        {
            try
            {
                using var leaving = new NamedPipeClientStream(".", name, PipeDirection.InOut);
                leaving.Connect(200);
            }
            catch (TimeoutException) { }
            await Task.Delay(5);
        }

        await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
        await pipe.ConnectAsync(5000);
        using var reader = new StreamReader(pipe);
        await using var writer = new StreamWriter(pipe) { AutoFlush = true };
        await writer.WriteLineAsync("status");
        Assert.Equal("echo status", await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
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
        var serving = HostPipe.Serve(request => Task.FromResult("echo " + request), stop.Token, name);
        for (var i = 0; i < 50 && !LocalPipe.Exists(name); i++) await Task.Delay(20);

        for (var i = 0; i < 20; i++)
        {
            Assert.True(LocalPipe.Exists(name));
            Assert.Equal("echo status", await HostPipe.Ask("status", TimeSpan.FromSeconds(5), name));
        }

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serving);
    }
}
