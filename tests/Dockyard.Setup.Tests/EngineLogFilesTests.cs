using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Logs")]
public sealed class EngineLogFilesTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("dy-logs").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void The_runs_of_the_Mac_s_engine_are_found_newest_first()
    {
        foreach (var name in new[] { "vm-console.log", "vm-console.2.log", "host.log" }) File.WriteAllText(Path.Combine(folder, name), "");
        File.SetLastWriteTime(Path.Combine(folder, "vm-console.2.log"), new DateTime(2026, 12, 9, 14, 5, 6, DateTimeKind.Local));

        var found = EngineLogs.OnMac(folder);

        Assert.Equal([("Latest run", true), ("Run until 9 Dec 2026 14:05:06", false), (EngineLogs.HostTitle, true)], found.Select(f => (f.Title, f.IsLive)));
        Assert.Empty(EngineLogs.OnMac(Path.Combine(folder, "none")));
    }
}
