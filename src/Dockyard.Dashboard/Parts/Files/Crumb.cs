namespace Dockyard.Dashboard.Parts.Files;

sealed record Crumb(string Name, string Path, bool IsLast);
