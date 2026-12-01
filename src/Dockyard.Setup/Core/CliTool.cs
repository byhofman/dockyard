namespace Dockyard.Core;

// A command a package manager can bring: winget on Windows, Homebrew on macOS, apt or dnf on Linux. Where there is none,
// Dockyard puts its own pinned copy in place, when the tool has one.
sealed record CliTool(Component Id, string Title, string Command, string[] VersionArgs, string Winget, string Brew, string? Flag = null, string? Note = null)
{
    public ComponentInfo Info => new(Id, Title, Flag: Flag, Note: Note);
    public string FileName => OperatingSystem.IsWindows() ? Command + ".exe" : Command;
}
