namespace Dockyard.Core;

// The Dockyard source: Dockyard's pinned download of a tool, for where no package manager brings it, or when the source is
// Dockyard; and a version the user chose, where the tool's publisher has checksums to check it against.
interface IDockyardSource
{
    Task<SemVer?> Installed(CliTool tool);
    Release? Pinned(CliTool tool);
    bool CanChoose(CliTool tool) => false;
    // version: that one instead of the pinned one, only where CanChoose says so.
    Task Install(Action<string> log, CliTool tool, SemVer? version);
    Task Remove(Action<string> log, CliTool tool);
}
