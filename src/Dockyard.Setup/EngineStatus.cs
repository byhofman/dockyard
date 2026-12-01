namespace Dockyard.Setup;

// Version, Platform and the counts are null when the engine does not run, or did not say.
public sealed record EngineStatus(bool Running, string? Version, string? Platform, int? Containers, int? RunningContainers);
