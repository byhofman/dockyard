using Dockyard.Shared;

namespace Dockyard.Setup.Tests;

public sealed class LocalPipeTests
{
    [Fact]
    public async Task A_line_the_handler_fails_on_is_written_down_and_the_next_one_is_served()
    {
        var name = $"dockyard-local-test-{Guid.NewGuid():N}";
        List<string> handled = [];
        List<string> logged = [];
        LocalPipe.Serve(name, line =>
        {
            if (line == "boom") throw new KeyNotFoundException("no such command");
            lock (handled) handled.Add(line);
        }, line => { lock (logged) logged.Add(line); });

        Assert.True(await Send(name, "boom"));
        for (var i = 0; i < 100 && Count(logged) == 0; i++) await Task.Delay(20);
        // On Linux a line sent while the server makes its next instance can be lost, so it is sent until it arrives.
        for (var i = 0; i < 50 && Count(handled) == 0; i++)
        {
            await Send(name, "show");
            for (var wait = 0; wait < 10 && Count(handled) == 0; wait++) await Task.Delay(20);
        }

        lock (handled) Assert.Equal(["show"], handled.Distinct());
        lock (logged)
        {
            var line = Assert.Single(logged);
            Assert.StartsWith($"pipe {name}: 'boom' failed: System.Collections.Generic.KeyNotFoundException: no such command", line);
            Assert.Contains("   at ", line);
        }
    }

    static int Count(List<string> list)
    {
        lock (list) return list.Count;
    }

    static async Task<bool> Send(string name, string line)
    {
        for (var i = 0; i < 100; i++)
        {
            if (LocalPipe.TrySend(name, line)) return true;
            await Task.Delay(20);
        }
        return false;
    }
}
