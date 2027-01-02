namespace Dockyard.Setup;

// A log an engine leaves on this computer, for the dashboard to show. A live one is still written to.
public sealed record EngineLogFile(string Title, string Path, bool IsLive);
