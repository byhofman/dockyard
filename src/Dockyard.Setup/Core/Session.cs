using System.Runtime.InteropServices;

namespace Dockyard.Core;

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
