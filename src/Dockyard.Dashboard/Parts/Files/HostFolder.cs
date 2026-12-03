using System.Text.RegularExpressions;
using Dockyard.Dashboard.Common;
using Dockyard.Engine.Transport;
using Dockyard.Hosts;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Parts.Files;

// Where a bind mount's source is as this computer sees it, or null when it is on another machine. Like a volume's folder,
// it is only ever built from a path of plain segments, so nothing an engine reports can send the file manager elsewhere.
static partial class HostFolder
{
    public static HostOs Current => OperatingSystem.IsWindows() ? HostOs.Windows : OperatingSystem.IsMacOS() ? HostOs.MacOS : HostOs.Linux;

    public static string? For(HostOs host, EngineId? engine, EndpointKind endpoint, bool windowsEngine, string source)
    {
        switch (host)
        {
            case HostOs.Windows when windowsEngine && endpoint == EndpointKind.NamedPipe && IsWindowsPath(source):
                return source;
            case HostOs.Windows when !windowsEngine && engine == EngineId.Linux && endpoint == EndpointKind.NamedPipe && IsLinuxPath(source):
                return DriveMount().Match(source) is { Success: true } drive
                    ? char.ToUpperInvariant(drive.Groups[1].Value[0]) + @":\" + drive.Groups[2].Value.TrimStart('/').Replace('/', '\\')
                    : $@"\\wsl.localhost\{WslPaths.DistroName}" + source.Replace('/', '\\');
            case HostOs.Linux when !windowsEngine && endpoint == EndpointKind.Unix && IsLinuxPath(source):
                return source;
            // Only the home folders are shared into the VM, at the same place.
            case HostOs.MacOS when !windowsEngine && endpoint == EndpointKind.Unix && IsLinuxPath(source) && source.StartsWith("/Users/", StringComparison.Ordinal):
                return source;
            default:
                return null;
        }
    }

    // Whether the engine runs on this computer, so that a path a container was given from here is a path here too.
    public static bool EngineIsLocal(HostOs host, EngineId? engine, EndpointKind endpoint, bool windowsEngine) => host switch
    {
        HostOs.Windows => endpoint == EndpointKind.NamedPipe && (windowsEngine || engine == EngineId.Linux),
        _ => endpoint == EndpointKind.Unix && !windowsEngine,
    };

    internal static bool IsLinuxPath(string path) =>
        path.StartsWith('/') && !path.Contains('\\') && (path == "/" || Plain(path.TrimEnd('/').Split('/')[1..]));

    internal static bool IsWindowsPath(string path) =>
        WindowsRoot().IsMatch(path) && !path.Contains('/') && (path.Length == 3 || Plain(path.TrimEnd('\\').Split('\\')[1..]));

    static bool Plain(string[] segments) =>
        segments.All(s => s.Length > 0 && s != "." && s != ".." && !s.Contains('\0') && !s.Contains(':'));

    [GeneratedRegex(@"^[A-Za-z]:\\")]
    private static partial Regex WindowsRoot();

    // WSL mounts Windows' drives at /mnt/<letter> (image/wsl/etc/wsl.conf keeps the default automount root), and setup links
    // /<letter> to each (WslDistro.DriveLinksScript), which is where the agent sends docker -v C:\x (WindowsPaths.ToLinux).
    [GeneratedRegex("^/(?:mnt/)?([a-zA-Z])(/.*)?$")]
    private static partial Regex DriveMount();
}
