using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class EngineStartCommand(CliEnvironment env) : AsyncCommand<EngineSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EngineSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.StartEngine(s.Engine);
        env.Console.WriteLine($"{s.Engine} runs");
        return 0;
    }
}
