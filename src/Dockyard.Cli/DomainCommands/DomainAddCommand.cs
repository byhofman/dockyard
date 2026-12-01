using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

// The check against public DNS comes before the approval, so a domain that exists is not taken over by accident.
sealed class DomainAddCommand(CliEnvironment env) : AsyncCommand<DomainAddSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, DomainAddSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        if (setup.DomainProblem(s.Domain) is { } problem) throw new UsageException(problem);
        var check = await setup.CheckPublic(s.Domain, cancellation);
        if (check.Exists == true && !s.EvenIfPublic) throw new UsageException($"{check.Warning} Add --even-if-public to declare it anyway.");
        if (check.Warning is { } warning) env.Console.WriteLine("warning: " + warning);
        await setup.DeclareDomain(s.Domain, new ProgressRenderer(env.Console, env.Error));
        return 0;
    }
}
