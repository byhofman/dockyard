using System.Text;

namespace Dockyard.Engine;

public static class DomainNames
{
    public const string Zone = "dockyard.internal";
    public const string PortLabel = "dockyard.port";
    // People moving from OrbStack have this label in their Compose files already.
    public const string OrbStackPortLabel = "dev.orbstack.http-port";

    static string Clean(string name)
    {
        var builder = new StringBuilder();
        foreach (var c in name.ToLowerInvariant())
            builder.Append(char.IsAsciiLetterOrDigit(c) ? c : '-');
        return builder.ToString().Trim('-');
    }

    public static bool InZone(string name) => Under(name, Zone);

    public static bool Under(string name, string zone) => name == zone || name.EndsWith("." + zone, StringComparison.Ordinal);

    // A declared domain goes into CoreDNS's configuration and a file name, so only plain lower case labels, two or more.
    public static bool IsDeclarable(string zone) =>
        zone.Length <= 253 && !Under(zone, Zone) && !Under(Zone, zone) && zone.Split('.') is { Length: >= 2 } labels
        && labels.All(l => l.Length is > 0 and <= 63 && l[0] != '-' && l[^1] != '-' && l.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'));

    // <host>.<cluster>.dockyard.internal is for a kind cluster's ingress: the cluster's own Ingress rules pick the service.
    // A container's name has one label, so the two never meet.
    // Matched against the clusters there are, longest first: a cluster's name may have a dot in it itself.
    public static string? ClusterOf(string name, IEnumerable<string> clusters) => clusters
        .Where(c => name.EndsWith($".{c}.{Zone}", StringComparison.Ordinal) && name.Length > c.Length + Zone.Length + 2 && name[0] != '.')
        .OrderByDescending(c => c.Length)
        .FirstOrDefault();

    // A flat name on purpose: a certificate's wildcard covers exactly one label, so web.shop.dockyard.internal would need a
    // new certificate per project and the app holding the CA to answer for each.
    public static IEnumerable<string> For(string containerName, string? project, string? service)
    {
        var own = Clean(containerName);
        if (own.Length > 0) yield return $"{own}.{Zone}";
        if (project is { Length: > 0 } && service is { Length: > 0 }) yield return $"{Clean(project)}-{Clean(service)}.{Zone}";
    }

    // Chosen by the user over labelled over detected. Among what is listening or exposed, the usual web ports first,
    // since an app often also opens a debug or metrics port with a lower number.
    static readonly int[] WebPorts = [80, 8080, 3000, 8000, 5000, 4000, 5173, 4200, 8888, 9000];

    public static int? PickPort(int? chosen, int? label, IEnumerable<int> listening, IEnumerable<int> exposed)
    {
        if (chosen is { } c) return c;
        if (label is { } l) return l;
        var heard = listening.ToHashSet();
        var declared = exposed.ToHashSet();
        foreach (var port in WebPorts) if (heard.Contains(port)) return port;
        foreach (var port in WebPorts) if (declared.Contains(port)) return port;
        if (heard.Count > 0) return heard.Min();
        return declared.Count > 0 ? declared.Min() : null;
    }

    public static int? LabelPort(IReadOnlyDictionary<string, string>? labels) =>
        labels is not null && (labels.TryGetValue(PortLabel, out var a) || labels.TryGetValue(OrbStackPortLabel, out a)) && int.TryParse(a, out var port) && port is > 0 and <= 65535 ? port : null;
}
