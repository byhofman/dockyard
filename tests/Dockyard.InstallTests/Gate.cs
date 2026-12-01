
namespace Dockyard.InstallTests;

public static class Gate
{
    public static bool Flag(string name) => Environment.GetEnvironmentVariable(name) == "1";

    public static InstallOs Current =>
        OperatingSystem.IsWindows() ? InstallOs.Windows : OperatingSystem.IsMacOS() ? InstallOs.MacOS : OperatingSystem.IsLinux() ? InstallOs.Linux : InstallOs.None;

    public static bool On(InstallOs declared) => SkipReason(declared, Current, Flag("DOCKYARD_INSTALL_TESTS")) is null;

    public static string? SkipReason(InstallOs declared, InstallOs current, bool enabled) =>
        !enabled ? "Install tests install Dockyard for real; set DOCKYARD_INSTALL_TESTS=1"
        : !declared.HasFlag(current) || current == InstallOs.None ? $"Runs on {declared} only"
        : null;
}
