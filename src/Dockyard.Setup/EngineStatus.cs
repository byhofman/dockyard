using Dockyard.Core;

namespace Dockyard.Setup;

// Version, Platform and the counts are null when the engine does not run, or did not say. Recovery is what dockyard-host
// did about an engine that stopped without being asked, when it did something.
public sealed record EngineStatus(bool Running, string? Version, string? Platform, int? Containers, int? RunningContainers, EngineRecovery? Recovery = null);
