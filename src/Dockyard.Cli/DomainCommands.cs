using System.ComponentModel;
using System.Text.Json.Nodes;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

class DomainSettings : CommandSettings
{
    [CommandArgument(0, "<domain>")]
    [Description("A domain of your own, such as dev.example.com")]
    public string Domain { get; init; } = "";
}

sealed class DomainAddSettings : DomainSettings
{
    [CommandOption("--even-if-public")]
    [Description("Declare it even though it exists in public DNS: this computer then gets Dockyard's answers for it instead")]
    public bool EvenIfPublic { get; init; }
}

sealed class DomainListCommand(CliEnvironment env) : Command<ListSettings>
{
    public override int Execute(CommandContext context, ListSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var list = new CliList("DOMAIN", "ISSUER");
        foreach (var domain in setup.ListDomains())
            list.Add(domain, [domain, Kind.CertManager.DomainIssuerName(domain)], new JsonObject { ["domain"] = domain, ["issuer"] = Kind.CertManager.DomainIssuerName(domain) });
        list.Write(env.Console, s);
        return 0;
    }
}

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

sealed class DomainRemoveCommand(CliEnvironment env) : AsyncCommand<DomainSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, DomainSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.RemoveDomain(s.Domain, new ProgressRenderer(env.Console, env.Error));
        return 0;
    }
}
