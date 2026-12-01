using Dockyard.Core;
using Dockyard.Hosts;
using Dockyard.Kind;

namespace Dockyard.Setup;

public sealed partial class DockyardSetup
{
    public IReadOnlyList<string> ListDomains()
    {
        settings.Reload();
        return [.. settings.DeclaredDomains];
    }

    // Why it cannot be declared, or null.
    public string? DomainProblem(string domain)
    {
        settings.Reload();
        return DeclaredDomains.Problem(DeclaredDomains.Normalize(domain), settings.DeclaredDomains);
    }

    // Said before the approval, when the domain exists in public DNS or that could not be checked.
    public Task<PublicDomainCheck> CheckPublic(string domain, CancellationToken ct = default) =>
        DeclaredDomains.CheckPublic(DeclaredDomains.Normalize(domain), new PublicDns(), ct);

    // Running clusters follow at once; a stopped one when it is made again.
    public async Task DeclareDomain(string domain, IProgress<SetupProgress> progress)
    {
        var log = Log(progress);
        domain = DeclaredDomains.Normalize(domain);
        await DomainDeclaration.Declare(host, settings, domain, log);
        log($"Dockyard answers for {domain}: an Ingress host or annotated LoadBalancer service under it resolves on this computer and in every container");
        await ClusterDomains.ApplyToRunning(host.Engines[0].Context, DomainIssuers, [], log);
    }

    public async Task RemoveDomain(string domain, IProgress<SetupProgress> progress)
    {
        var log = Log(progress);
        domain = DeclaredDomains.Normalize(domain);
        await DomainDeclaration.Remove(host, settings, domain, log);
        await ClusterDomains.ApplyToRunning(host.Engines[0].Context, DomainIssuers, [domain], log);
    }

    // For a kind cluster: each declared domain, with a CA for its cert-manager below the domain's root.
    public Task<IReadOnlyList<DomainIssuer>> DomainIssuers(string cluster)
    {
        if (!ClusterName().IsMatch(cluster)) throw new ArgumentException($"{cluster} is not a cluster name");
        return DomainDeclaration.Issuers(host, settings, cluster);
    }
}
