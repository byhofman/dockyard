namespace Dockyard.Core;

// The Dockyard source: Dockyard's pinned download of a tool, for where no package manager brings it, or when the source is Dockyard.
interface IDockyardSource
{
    Task<SemVer?> Installed(CliTool tool);
    Release? Pinned(CliTool tool);
    Task Install(Action<string> log, CliTool tool);
    Task Remove(Action<string> log, CliTool tool);
}
