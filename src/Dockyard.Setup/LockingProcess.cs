namespace Dockyard.Setup;

// A running process that holds the folder of a tool an update would replace.
public sealed record LockingProcess(int Id, string Name, string? CommandLine);
