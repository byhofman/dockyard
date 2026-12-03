using Dockyard.Setup;
using Spectre.Console;

namespace Dockyard.Cli;

// What a command runs against: the library, the terminal and the session it runs in. The tests bring their own.
sealed record CliEnvironment(Func<string?, DockyardSetup> NewSetup, IAnsiConsole Console, TextWriter Error, bool HasTerminal, bool HasDesktop, IDashboardLauncher Dashboard, IShellLauncher Shell)
{
    // Opens the address in the person's browser; false when there is none to open it in.
    public Func<string, bool> Browser { get; init; } = SystemBrowser.Open;

    public Dockyard.Core.ErrorLog Errors { get; init; } = Dockyard.Core.ErrorLog.For("cli");

    // localAssets: the folder --assets names, which Dockyard's own files come from instead of a download.
    public DockyardSetup Setup(string? localAssets = null) => NewSetup(localAssets);

    public static CliEnvironment ForThisMachine() => new(
        DockyardSetup.ForThisMachine,
        AnsiConsole.Console,
        System.Console.Error,
        DockyardSetup.HasTerminal,
        DockyardSetup.HasDesktop,
        new SystemDashboardLauncher(),
        new SystemShellLauncher());
}
