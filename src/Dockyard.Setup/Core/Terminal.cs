using System.Runtime.InteropServices;

namespace Dockyard.Core;

// Whether a person can be asked here, for setup's choices and for sudo's password alike: both read the terminal that the
// input and the output are. The one-liners hand setup the terminal when they are piped into sh.
static partial class Terminal
{
    public static bool IsAttached => !Console.IsInputRedirected && !Console.IsOutputRedirected;

    // Whether sudo or pkexec can ask for a password here. They ask on the controlling terminal themselves, so they still can
    // when setup's output goes to a pipe, as with dockyard setup --silent | tee, unlike setup's own questions.
    public static bool ElevationCanAsk => !OperatingSystem.IsWindows() && ElevationCanAskWith(ControllingTerminalOpens(), !Console.IsInputRedirected, !Console.IsErrorRedirected);

    internal static bool ElevationCanAskWith(bool controllingTerminal, bool inputIsTerminal, bool errorIsTerminal) =>
        controllingTerminal && (inputIsTerminal || errorIsTerminal);

    static bool ControllingTerminalOpens()
    {
        try
        {
            using var tty = new FileStream("/dev/tty", FileMode.Open, FileAccess.ReadWrite);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    const int ParentProcess = -1;

    public static void AttachParent()
    {
        if (!OperatingSystem.IsWindows()) return;
        // The prompt the parent printed is on the line the output would otherwise start on.
        if (AttachConsole(ParentProcess)) Console.WriteLine();
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);
}

// Windows and macOS have a desktop for any interactive session that is not over SSH; Linux has one when a display is set.
static class Session
{
    public static bool HasDesktop() => HasDesktop(
        OperatingSystem.IsWindows() ? OSPlatform.Windows : OperatingSystem.IsMacOS() ? OSPlatform.OSX : OSPlatform.Linux,
        Environment.UserInteractive,
        Environment.GetEnvironmentVariable);

    public static bool HasDesktop(OSPlatform os, bool interactive, Func<string, string?> environment)
    {
        if (!interactive) return false;
        if (os == OSPlatform.Linux) return !string.IsNullOrEmpty(environment("DISPLAY")) || !string.IsNullOrEmpty(environment("WAYLAND_DISPLAY"));
        return string.IsNullOrEmpty(environment("SSH_CONNECTION"));
    }
}
