using Dockyard.Core;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Setup")]
public sealed class StopProcessesTests
{
    [Fact]
    public async Task Stopping_an_app_by_its_path_never_stops_this_process()
    {
        var runner = new FakeRunner().Returns($"101\n{Environment.ProcessId}\n202\n");

        await runner.StopMatching("/dockyard-dashboard$");

        Assert.Equal(["pgrep -f /dockyard-dashboard$", "kill 101", "kill 202"], runner.Commands);
    }

    [Fact]
    public async Task Nothing_running_stops_nothing()
    {
        var runner = new FakeRunner().Returns("", exitCode: 1);

        await runner.StopMatching("/dockyard-tray$");

        Assert.Equal(["pgrep -f /dockyard-tray$"], runner.Commands);
    }
}
