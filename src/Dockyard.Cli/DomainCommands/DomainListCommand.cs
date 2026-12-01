using System.Text.Json.Nodes;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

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
