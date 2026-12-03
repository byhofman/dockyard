namespace Dockyard.Dashboard.Parts.Logs;

sealed record LogSource(string Id, bool Tty, string? Prefix);
