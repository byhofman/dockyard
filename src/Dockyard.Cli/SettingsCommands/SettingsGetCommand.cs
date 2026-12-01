using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class SettingsGetCommand(CliEnvironment env) : Command<SettingKeySettings>
{
    public override int Execute(CommandContext context, SettingKeySettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        env.Console.WriteLine(setup.GetSetting(s.Key));
        return 0;
    }
}
