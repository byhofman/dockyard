namespace Dockyard.Engine;

public sealed record ScanReport(string Image, IReadOnlyList<Vulnerability> Vulnerabilities)
{
    public int Count(Severity severity) => Vulnerabilities.Count(v => v.Severity == severity);
    public bool Any(Severity atLeast) => Vulnerabilities.Any(v => v.Severity >= atLeast);
    public string Summary => Vulnerabilities.Count == 0 ? "No known vulnerabilities"
        : string.Join(", ", VulnerabilityScanner.Severities.Where(s => Count(s) > 0).Select(s => $"{Count(s)} {s.ToString().ToLowerInvariant()}"));
}
