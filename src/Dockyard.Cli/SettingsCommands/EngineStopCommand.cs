using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class EngineStopCommand(CliEnvironment env) : AsyncCommand<EngineSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EngineSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.StopEngine(s.Engine);
        env.Console.WriteLine($"{s.Engine} is stopped");
        return 0;
    }
}
