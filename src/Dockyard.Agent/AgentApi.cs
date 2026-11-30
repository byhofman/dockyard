using System.Text;
using System.Text.Json;
using Dockyard.Engine;

namespace Dockyard.Agent;

sealed class AgentApi(DomainTable table, DomainProxy proxy, Services? services = null, ClusterServices? clusters = null, ResourceSaver? saver = null)
{
    public async Task Handle(Stream stream, CancellationToken ct)
    {
        using var reader = new StreamReader(stream, leaveOpen: true);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        while (await Lines.Read(reader, ct) is { } line)
            await writer.WriteLineAsync(JsonSerializer.Serialize(Reply(line), AgentApiJson.Default.AgentReply));
    }

    public AgentReply Reply(string line)
    {
        try
        {
            var request = JsonSerializer.Deserialize(line, AgentApiJson.Default.AgentRequest);
            switch (request?.Op)
            {
                case "domains": return new AgentReply { Domains = table.List(), Https = proxy.HasCertificate };
                case "choose-port" when request is { Container: { } container }:
                    table.Choose(container, request.Port);
                    return new AgentReply { Domains = table.List(), Https = proxy.HasCertificate };
                case "names" when request is { On: { } on }:
                    table.Enabled = on;
                    services?.NamesChanged();
                    return new AgentReply();
                case "zones" when request is { Zones: { } zones }:
                    table.SetZones(zones);
                    return new AgentReply();
                case "tls" when request is { Cert: { } cert, Key: { } key }:
                    proxy.SetCertificate(cert, key);
                    services?.SetCertificate(cert, key);
                    return new AgentReply();
                case "host-names":
                    var (hostZones, records) = services?.HostNames(GuestAddresses.HostLoopback) ?? HostNamesWithoutServices();
                    return new AgentReply
                    {
                        Zones = hostZones,
                        Records = [.. records.Select(r => new NameRecord { Name = r.Name, Address = r.Address.ToString() })],
                    };
                case "cluster-wants" when request is { Wants: { } wants } && clusters is not null:
                    clusters.SetWants(wants);
                    return new AgentReply();
                case "cluster-status" when clusters is not null:
                    var status = clusters.Status();
                    return new AgentReply { Clusters = [.. status.Clusters], ClusterErrors = [.. status.Errors] };
                case "idle" when saver is not null:
                    saver.FreeAfter = request.FreeAfter is > 0 and var seconds ? TimeSpan.FromSeconds(seconds) : null;
                    return new AgentReply { IdleSeconds = (long?)saver.Idle?.TotalSeconds };
                default: return new AgentReply { Error = "unknown request" };
            }
        }
        catch (Exception e) when (e is JsonException or System.Security.Cryptography.CryptographicException or ArgumentException)
        {
            return new AgentReply { Error = e.Message };
        }
    }

    (List<string> Zones, List<(string Name, System.Net.IPAddress Address)> Records) HostNamesWithoutServices()
    {
        var zones = ServiceConfig.Zones(table.Zones());
        return (zones, ServiceConfig.Records(GuestAddresses.HostLoopback, table.Names(), table.Clusters().Select(c => c.Cluster), [], zones));
    }
}
