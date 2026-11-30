namespace Dockyard.Engine;

// The zones the agent answers for and every name in them, with the addresses that work from the host.
public sealed record HostNames(IReadOnlyList<string> Zones, IReadOnlyList<NameRecord> Records);
