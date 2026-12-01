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
        Assert.True(await Send(name, "show"));
        for (var i = 0; i < 100 && Count(handled) == 0; i++) await Task.Delay(20);

        lock (handled) Assert.Equal(["show"], handled);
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
