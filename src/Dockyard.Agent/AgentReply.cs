using Dockyard.Engine;

namespace Dockyard.Agent;

sealed class AgentReply
{
    public string? Error { get; set; }
    public List<DomainInfo>? Domains { get; set; }
    public bool Https { get; set; }
    public List<ClusterStatus>? Clusters { get; set; }
    public List<string>? ClusterErrors { get; set; }
    public long? IdleSeconds { get; set; }
    public List<string>? Zones { get; set; }
    public List<NameRecord>? Records { get; set; }
}
