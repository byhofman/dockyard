using Dockyard.Setup;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class UninstallCommand(CliEnvironment env) : AsyncCommand<UninstallSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, UninstallSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.Uninstall(s.RemoveData, new ProgressRenderer(env.Console, env.Error), SetupArguments.Silent(s.Silent, env.HasTerminal), [.. s.Keep.SelectMany(k => k.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))]);
        return 0;
    }
}
