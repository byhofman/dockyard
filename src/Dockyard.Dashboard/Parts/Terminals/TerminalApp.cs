namespace Dockyard.Dashboard.Parts.Terminals;

sealed record TerminalApp(TerminalKind Kind, string Path)
{
    public static readonly TerminalApp WindowsConsole = new(TerminalKind.WindowsConsole, "docker");
    public static readonly TerminalApp MacTerminal = new(TerminalKind.MacTerminal, "osascript");
}
