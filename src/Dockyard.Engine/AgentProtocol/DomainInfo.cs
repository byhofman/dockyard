namespace Dockyard.Engine;

public sealed record DomainInfo(string ContainerId, string Domain, int? Port, bool PortIsChosen);
