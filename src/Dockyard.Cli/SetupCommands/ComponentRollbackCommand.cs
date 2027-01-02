using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ComponentRollbackCommand(CliEnvironment env) : AsyncCommand<ComponentRollbackSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ComponentRollbackSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var plan = await setup.PlanRollBack(s.Flag);
        foreach (var warning in plan.Warnings) env.Error.WriteLine($"Warning: {warning}");
        if (plan.Warnings.Count > 0 && !s.Force) throw new InvalidOperationException("Nothing was changed. Add --force to go back all the same.");
        await setup.RollBack(plan, new ProgressRenderer(env.Console, env.Error));
        foreach (var move in plan.Moves) env.Console.WriteLine($"{move.Title} is held at {move.To}; dockyard component target {move.Id} latest lets it follow the newest again");
        return 0;
    }
}
