using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class EngineDescribeCommand(CliEnvironment env) : AsyncCommand<EngineDescribeSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EngineDescribeSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var status = await setup.Status(s.Engine);
        var engine = setup.Engines.First(e => e.Id == s.Engine);
        EngineListCommand.Details(engine, status, engine.Id == setup.ActiveEngine()).Write(env.Console, s);
        return 0;
    }
}
