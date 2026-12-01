using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class SettingsDescribeCommand(CliEnvironment env) : Command<SettingDescribeSettings>
{
    public override int Execute(CommandContext context, SettingDescribeSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var definition = setup.SettingDefinitions.FirstOrDefault(d => d.Key == s.Key)
            ?? throw new UsageException($"There is no setting {s.Key}. Settings: {string.Join(", ", setup.SettingDefinitions.Select(d => d.Key))}");
        SettingsListCommand.Details(setup, definition).Write(env.Console, s);
        return 0;
    }
}
