using System.Collections.Concurrent;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Dockyard.Core;

[SupportedOSPlatform("windows")]
static class WslShells
{
    // The user's distros as WSL registers them, without Dockyard's own and Docker Desktop's.
    public static IReadOnlyList<string> Distros()
    {
        using var lxss = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
        if (lxss is null) return [];
        List<string> names = [];
        foreach (var guid in lxss.GetSubKeyNames())
        {
            using var key = lxss.OpenSubKey(guid);
            if (key?.GetValue("DistributionName") is string name && !string.Equals(name, Dockyard.Shared.WslPaths.DistroName, StringComparison.OrdinalIgnoreCase)
                && !name.StartsWith("docker-desktop", StringComparison.OrdinalIgnoreCase))
                names.Add(name);
        }
        return names.Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    static readonly ConcurrentDictionary<string, (WslHome Home, DateTime At)> Known = new(StringComparer.OrdinalIgnoreCase);

    // Starts the distro once a minute at most: writing a block and checking it afterwards ask the same.
    public static WslHome Home(string distro)
    {
        if (Known.TryGetValue(distro, out var known) && DateTime.UtcNow - known.At < TimeSpan.FromMinutes(1)) return known.Home;
        var r = Task.Run(() => Shell.Run("wsl.exe", ["-d", distro, "-e", "sh", "-c", "printf '%s\\n' \"$HOME\"; getent passwd \"$(id -un)\" | cut -d: -f7"], TimeSpan.FromSeconds(60)))
            .GetAwaiter().GetResult();
        var lines = r.Output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (r.ExitCode != 0 || lines.Length == 0 || !lines[0].StartsWith('/'))
            throw new IOException($"WSL could not start {distro}: {(r.Error + r.Output).Trim()}");
        var home = new WslHome(@"\\wsl$\" + distro + lines[0].Replace('/', '\\'), lines.Length > 1 ? lines[1] : "bash");
        Known[distro] = (home, DateTime.UtcNow);
        return home;
    }
}
