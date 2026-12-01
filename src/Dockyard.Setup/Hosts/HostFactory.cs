using Dockyard.Core;

namespace Dockyard.Hosts;

static class HostFactory
{
    // localAssets: the folder --assets names, which Dockyard's own files come from instead of a download.
    public static IEngineHost Create(string? localAssets = null)
    {
        if (OperatingSystem.IsWindows()) return new WindowsHost(ProcessRunner.Instance, localAssets);
        if (OperatingSystem.IsLinux()) return new LinuxHost(ProcessRunner.Instance, localAssets);
        if (OperatingSystem.IsMacOS()) return new MacHost(ProcessRunner.Instance, localAssets: localAssets);
        throw new PlatformNotSupportedException("Dockyard runs on Windows, Linux and macOS");
    }
}
