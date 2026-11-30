namespace Dockyard.Engine;

sealed class AgentMessage
{
    public string? Op { get; set; }
    public string? Container { get; set; }
    public int? Port { get; set; }
    public string? Cert { get; set; }
    public string? Key { get; set; }
    public bool? On { get; set; }
    public string? Error { get; set; }
    public List<DomainInfo>? Domains { get; set; }
    public bool Https { get; set; }
    public List<ClusterWant>? Wants { get; set; }
    public List<ClusterStatus>? Clusters { get; set; }
    public List<string>? ClusterErrors { get; set; }
    public int? FreeAfter { get; set; }
    public long? IdleSeconds { get; set; }
    public List<string>? Zones { get; set; }
    public List<NameRecord>? Records { get; set; }
}
