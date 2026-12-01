using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Dockyard.Core;

static class OsInfo
{
    [SupportedOSPlatform("windows")]
    public static string? InstallationType()
    {
        using var version = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        return version?.GetValue("InstallationType") as string;
    }

    public static bool IsClientSku(string? installationType) => installationType == "Client";
}
