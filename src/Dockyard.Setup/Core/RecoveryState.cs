namespace Dockyard.Core;

// Unhealthy: the engine runs and does not answer, and dockyard-host restarts it if that lasts.
public enum RecoveryState { Starting, Restarted, GaveUp, Unhealthy }
