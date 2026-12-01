using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class EngineUseCommand(CliEnvironment env) : AsyncCommand<EngineSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EngineSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.UseEngine(s.Engine);
        env.Console.WriteLine($"docker uses {s.Engine}");
        return 0;
    }
}
