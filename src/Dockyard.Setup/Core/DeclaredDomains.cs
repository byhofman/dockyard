using System.Text.RegularExpressions;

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
}
