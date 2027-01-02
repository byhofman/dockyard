using System.Globalization;
using Dockyard.Setup;

namespace Dockyard.Hosts;

// The logs an engine leaves on this computer, newest first. On a Mac dockyard-host keeps the console log of each of the
// VM's last runs, as vm-console.log, vm-console.1.log and so on, where the first error of a crash stays readable.
static class EngineLogs
{
    public const string HostTitle = "Starts and stops";
    const int Runs = 5;

    public static IReadOnlyList<EngineLogFile> OnMac(string folder)
    {
        var found = new List<EngineLogFile>();
        for (var n = 0; n < Runs; n++)
        {
            var file = new FileInfo(Path.Combine(folder, n == 0 ? "vm-console.log" : $"vm-console.{n}.log"));
            if (!file.Exists) continue;
            var until = file.LastWriteTime.ToString("d MMM yyyy HH:mm:ss", CultureInfo.InvariantCulture);
            found.Add(new(n == 0 ? "Latest run" : $"Run until {until}", file.FullName, IsLive: n == 0));
        }
        return [.. found, .. Host(Path.Combine(folder, "host.log"))];
    }

    public static IReadOnlyList<EngineLogFile> Host(string file) => File.Exists(file) ? [new(HostTitle, file, IsLive: true)] : [];
}
