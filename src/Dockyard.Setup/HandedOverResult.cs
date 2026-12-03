namespace Dockyard.Setup;

public sealed record HandedOverResult(bool Ok, string Message, DateTimeOffset At);
