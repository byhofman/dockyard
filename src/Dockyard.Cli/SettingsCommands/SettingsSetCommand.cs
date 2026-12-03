using Dockyard.Setup;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class SettingsSetCommand(CliEnvironment env) : AsyncCommand<SettingSetSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, SettingSetSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        if (s.Key.StartsWith(SettingDefinitions.EngineFilePrefix, StringComparison.Ordinal))
        {
            if (s.Value is not null) throw new ArgumentException("An engine's settings are a file: dockyard config apply --file <file>, or leave the value out to edit them");
            return await ConfigEdit.Run(setup, s.Key[SettingDefinitions.EngineFilePrefix.Length..], env);
        }
        await setup.SetSetting(s.Key, s.Value ?? throw new UsageException($"{s.Key} needs a value"), new ProgressRenderer(env.Console, env.Error));
        return 0;
    }
}
