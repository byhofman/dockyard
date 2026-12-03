using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ConfigApplyCommand(CliEnvironment env) : AsyncCommand<ConfigFileSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ConfigFileSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.SetSetting(EngineFile.Key(setup, s.Engine), Files.Read(s.File)!, new ProgressRenderer(env.Console, env.Error));
        return 0;
    }
}
