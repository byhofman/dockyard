using Dockyard.Setup;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class HttpsCommand(CliEnvironment env) : AsyncCommand<HttpsSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, HttpsSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.SetSetting(SettingDefinitions.TrustedHttps, s.State, new ProgressRenderer(env.Console, env.Error));
        return 0;
    }
}
