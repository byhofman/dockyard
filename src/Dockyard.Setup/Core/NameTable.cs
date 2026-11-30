using System.Net;
using System.Net.Sockets;
using Dockyard.Engine;

namespace Dockyard.Core;

enum NameOutcome { Answer, NoData, NameError, NotOurs }

readonly record struct NameLookup(NameOutcome Outcome, IReadOnlyList<IPAddress> Addresses, string? Zone);

// The agent's names as the host answers them: the zones it owns, and in them exact names before the closest wildcard.
sealed class NameTable
{
    readonly List<string> zones;
    readonly Dictionary<string, List<IPAddress>> exact = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<IPAddress>> wildcards = new(StringComparer.Ordinal);

    public static readonly NameTable Empty = new([], []);

    public NameTable(IEnumerable<string> zones, IEnumerable<NameRecord> records)
    {
        this.zones = zones.Select(Normalize).Where(z => z.Length > 0).Distinct().OrderByDescending(z => z.Length).ToList();
        foreach (var record in records)
        {
            if (!IPAddress.TryParse(record.Address, out var address)) continue;
            var name = Normalize(record.Name);
            var (into, key) = name.StartsWith("*.", StringComparison.Ordinal) ? (wildcards, name[2..]) : (exact, name);
            if (key.Length == 0 || ZoneOf(key) is null) continue;
            if (!into.TryGetValue(key, out var list)) into[key] = list = [];
            list.Add(address);
        }
    }

    public IReadOnlyList<string> Zones => zones;

    static string Normalize(string name) => name.Trim().TrimEnd('.').ToLowerInvariant();

    string? ZoneOf(string name) => zones.FirstOrDefault(z => name == z || name.EndsWith("." + z, StringComparison.Ordinal));

    public NameLookup Lookup(string name, ushort type)
    {
        name = Normalize(name);
        if (ZoneOf(name) is not { } zone) return new(NameOutcome.NotOurs, [], null);
        if ((exact.GetValueOrDefault(name) ?? Wildcard(name, zone)) is { } addresses)
        {
            var family = type switch
            {
                DnsMessage.A => AddressFamily.InterNetwork,
                DnsMessage.Aaaa => AddressFamily.InterNetworkV6,
                _ => (AddressFamily?)null,
            };
            var matching = type == DnsMessage.Any ? addresses : addresses.Where(a => a.AddressFamily == family).ToList();
            return matching.Count > 0 ? new(NameOutcome.Answer, matching, zone) : new(NameOutcome.NoData, [], zone);
        }
        // The zone itself, and a name with names below it, exist without an address of their own.
        var suffix = "." + name;
        if (name == zone || exact.Keys.Concat(wildcards.Keys).Any(k => k == name || k.EndsWith(suffix, StringComparison.Ordinal)))
            return new(NameOutcome.NoData, [], zone);
        return new(NameOutcome.NameError, [], zone);
    }

    // The closest wildcard above the name, within its zone: *.dev covers a.dev and b.a.dev, but not dev.
    List<IPAddress>? Wildcard(string name, string zone)
    {
        for (var dot = name.IndexOf('.'); dot >= 0 && name.Length - dot - 1 >= zone.Length; dot = name.IndexOf('.', dot + 1))
            if (wildcards.TryGetValue(name[(dot + 1)..], out var found)) return found;
        return null;
    }
}
