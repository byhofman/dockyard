namespace Dockyard.Shared;

// What Dockyard.Setup asks dockyard-host for.
enum HostRequest
{
    Status,
    // Take on an engine that already runs.
    Attach,
    Start,
    Stop,
    DomainsOn,
    DomainsOff,
}
