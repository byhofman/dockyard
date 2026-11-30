using System.Text.RegularExpressions;
using Dockyard.Engine;
using Dockyard.Engine.Transport;
using Dockyard.Hosts;
using Dockyard.Kind;
using Dockyard.Setup;

namespace Dockyard.Core;

// A domain of the user's own, such as dev.example.com, that clusters publish to through external-dns and Dockyard answers
// for on this computer and in every container. Each gets a root CA constrained to it, trusted and routed with one approval.
static partial class DeclaredDomains
{
    [GeneratedRegex(@"^(?=.{1,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$")]
    private static partial Regex Name();

    // Names a computer resolves by its own rules, which a rule of Dockyard's would fight with or quietly lose to.
    static readonly string[] Reserved = [LocalCa.Zone, "local", "localhost", "arpa", "onion"];

    public static string Normalize(string domain) => domain.Trim().TrimEnd('.').ToLowerInvariant();

    static bool Under(string name, string parent) => name == parent || name.EndsWith("." + parent, StringComparison.Ordinal);

    // Why the domain cannot be declared, or null. It runs on both sides of the administrator step: the elevated one has
    // only the name and the certificate it was handed.
    public static string? Problem(string domain, IEnumerable<string> declared)
    {
        if (!Name().IsMatch(domain))
            return $"{domain} is not a domain Dockyard can answer for: two labels or more, such as dev.example.com, of lower case letters, digits and -";
        if (Reserved.FirstOrDefault(r => Under(domain, r) || Under(r, domain)) is { } reserved)
            return reserved == LocalCa.Zone ? $"{LocalCa.Zone} is Dockyard's own already" : $"{domain} is under .{reserved}, which computers resolve by rules of their own";
        if (declared.FirstOrDefault(d => Under(domain, d) || Under(d, domain)) is { } overlap)
            return overlap == domain ? $"{domain} is declared already" : $"{domain} overlaps {overlap}, which is declared already";
        return null;
    }

    // A domain that exists publicly stops resolving to the real one here, for this computer and its containers.
    public static async Task<PublicDomainCheck> CheckPublic(string domain, IPublicDns dns, CancellationToken ct = default)
    {
        var exists = await dns.HasZone(domain, ct);
        return new(exists, exists switch
        {
            true => $"{domain} exists in public DNS. Once declared, this computer and its containers get Dockyard's answers for every name under it instead of the real ones, until it is removed.",
            null => $"Whether {domain} exists in public DNS could not be checked. If it does, this computer and its containers get Dockyard's answers for it instead of the real ones.",
            false => null,
        });
    }

    public static string CertificateFile(IEngineHost host, string domain) => LocalCa.CertificateFile(host.DomainCaDirectory(domain));

    public static async Task Declare(IEngineHost host, Settings settings, string domain, Action<string> log)
    {
        settings.Reload();
        domain = Normalize(domain);
        if (Problem(domain, settings.DeclaredDomains) is { } problem) throw new ArgumentException(problem);
        var directory = host.DomainCaDirectory(domain);
        var keys = host.DomainCaKeys(domain);
        var made = await LocalCa.Load(directory, keys) is null;
        await LocalCa.LoadOrCreate(directory, keys, () => LocalCa.CreateForDomain(domain, DateTimeOffset.UtcNow));
        bool trusted;
        try
        {
            trusted = await host.DeclareDomain(log, domain, LocalCa.CertificateFile(directory));
        }
        catch
        {
            if (made) await LocalCa.Remove(directory, keys);
            throw;
        }
        if (!trusted)
            log($"The certificate authority for {domain} was not added to this computer's trust store, so browsers warn about HTTPS under it. Removing the domain and declaring it again asks again.");
        settings.DeclaredDomains = [.. settings.DeclaredDomains, domain];
        settings.Save();
        await Push(host, settings.DeclaredDomains, log);
    }

    public static async Task Remove(IEngineHost host, Settings settings, string domain, Action<string> log)
    {
        settings.Reload();
        domain = Normalize(domain);
        if (!settings.DeclaredDomains.Contains(domain)) throw new ArgumentException($"{domain} is not declared. Declared: {Listing(settings.DeclaredDomains)}");
        await host.RemoveDomain(log, domain, CertificateFile(host, domain), silent: false);
        await LocalCa.Remove(host.DomainCaDirectory(domain), host.DomainCaKeys(domain));
        settings.DeclaredDomains = [.. settings.DeclaredDomains.Where(d => d != domain)];
        settings.Save();
        await Push(host, settings.DeclaredDomains, log);
        log($"{domain} is no longer Dockyard's: its certificate authority is gone, and names under it resolve as they did before");
    }

    // Uninstall: each root out of the trust store and its key gone. The DNS rules go in the host's one administrator step,
    // and the settings with the rest.
    public static async Task RemoveCas(IEngineHost host, Func<string, string, Task> untrust)
    {
        foreach (var domain in Settings.Load().DeclaredDomains)
        {
            await untrust(domain, CertificateFile(host, domain));
            await LocalCa.Remove(host.DomainCaDirectory(domain), host.DomainCaKeys(domain));
        }
    }

    static string Listing(IReadOnlyList<string> domains) => domains.Count == 0 ? "none" : string.Join(", ", domains);

    // The agent keeps them, so a restarted agent has them too; the tray tells it again when it comes back.
    public static async Task Push(IEngineHost host, IReadOnlyList<string> domains, Action<string>? log = null)
    {
        if (AgentClient.For(DockerEndpoint.Parse(host.Engines[0].Endpoint)) is not { } agent) return;
        try { await agent.SetZonesAsync(domains); }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException)
        {
            log?.Invoke("Dockyard answers for declared domains once the engine runs");
        }
    }

    // For a kind cluster: each declared domain, with a CA for the cluster's cert-manager below the domain's root. A root
    // whose key cannot be read now leaves only the name, so external-dns still publishes to it.
    public static async Task<IReadOnlyList<DomainIssuer>> Issuers(IEngineHost host, Settings settings, string cluster)
    {
        settings.Reload();
        List<DomainIssuer> issuers = [];
        foreach (var domain in settings.DeclaredDomains)
        {
            PemPair? ca = null;
            try { ca = await LocalCa.Load(host.DomainCaDirectory(domain), host.DomainCaKeys(domain)); }
            catch (InvalidOperationException) { }
            if (ca is null || !LocalCa.IsDomainRoot(ca.Certificate, domain))
            {
                issuers.Add(new DomainIssuer(domain, null));
                continue;
            }
            var issued = LocalCa.ClusterIntermediateForDomain(ca, cluster, domain, DateTimeOffset.UtcNow);
            issuers.Add(new DomainIssuer(domain, issued.Certificate.TrimEnd() + "\n" + issued.Key.TrimEnd() + "\n" + ca.Certificate.TrimEnd() + "\n"));
        }
        return issuers;
    }
}
