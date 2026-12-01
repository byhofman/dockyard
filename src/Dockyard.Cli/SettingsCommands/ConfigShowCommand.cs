using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ConfigShowCommand(CliEnvironment env) : Command<ConfigSettings>
{
    public override int Execute(CommandContext context, ConfigSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        env.Console.WriteLine(setup.GetSetting(EngineFile.Key(setup, s.Engine)));
        return 0;
    }
}
