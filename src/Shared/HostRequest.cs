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
    // What dockyard-host did about an engine that stopped without being asked (EngineRecovery); answered while a start runs.
    Recovery,
}
