using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ConfigValidateCommand(CliEnvironment env) : AsyncCommand<ConfigFileSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ConfigFileSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var key = EngineFile.Key(setup, s.Engine);
        var json = Files.Read(s.File)!;
        if (await setup.CheckSetting(key, json) is { } problem)
        {
            env.Error.WriteLine(problem);
            return 1;
        }
        foreach (var overridden in setup.Overridden(key, json)) env.Console.WriteLine($"{overridden}: Dockyard sets this one itself, so yours is replaced");
        env.Console.WriteLine("The engine accepts these settings");
        return 0;
    }
}
