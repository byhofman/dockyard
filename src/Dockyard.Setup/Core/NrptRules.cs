using System.Net;
using System.Text.RegularExpressions;

namespace Dockyard.Core;

// Windows' Name Resolution Policy Table: one rule per zone of Dockyard's, sending only names in it to dockyard-host, so
// everything else keeps the DNS servers Windows was using. Rules carry a comment, so Dockyard finds its own again.
static partial class NrptRules
{
    public const string Comment = "Dockyard";

    // The zones go into a PowerShell command line, so they are held to plain DNS names first.
    [GeneratedRegex(@"^(?=.{1,253}$)[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)+$")]
    private static partial Regex ZoneName();

    public static string Namespace(string zone) =>
        ZoneName().IsMatch(zone) ? "." + zone : throw new ArgumentException($"{zone} is not a DNS name Dockyard can route", nameof(zone));

    static string List(IEnumerable<string> zones) => string.Join(", ", zones.Select(z => $"'{Namespace(z)}'"));

    // Dockyard's rules and any other rule for the same zones go first, so one rule answers for each and a zone no longer
    // wanted is gone.
    public static string Set(IReadOnlyCollection<string> zones, IPAddress server) =>
        $"$zones = @({List(zones)}); {Remove(zones)}; " +
        $"foreach ($zone in $zones) {{ Add-DnsClientNrptRule -Namespace $zone -NameServers '{server}' -Comment '{Comment}' | Out-Null }}";

    public static string Remove(IReadOnlyCollection<string> zones) =>
        $"$zones = @({List(zones)}); Get-DnsClientNrptRule | Where-Object {{ $_.Comment -eq '{Comment}' -or @($_.Namespace | Where-Object {{ $zones -contains $_ }}).Count -gt 0 }} | Remove-DnsClientNrptRule -Force";
}
