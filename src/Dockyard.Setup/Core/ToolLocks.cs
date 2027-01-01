using System.Diagnostics;
using System.Text.Json;

namespace Dockyard.Core;

// A process Windows lets run from winget's package folder holds it open, and winget cannot replace the package while it
// does: it removes the link, fails with "Access is denied", and leaves the tool without a command. So an update looks for
// them first. The command line is what finds one started through the link, whose executable path Windows leaves empty.
static class ToolLocks
{
    public static async Task<IReadOnlyList<LockingProcess>> Find(ICommandRunner runner, IEnumerable<CliTool> tools)
    {
        if (!OperatingSystem.IsWindows()) return [];
        var wanted = tools.Where(t => Directory.Exists(Winget.MachinePackages) && Directory.EnumerateDirectories(Winget.MachinePackages, t.Winget + "_*").Any()).ToList();
        if (wanted.Count == 0) return [];
        var r = await runner.RunWithin(TimeSpan.FromSeconds(30), "powershell", "-NoProfile", "-NonInteractive", "-Command",
            "Get-CimInstance Win32_Process | Select-Object ProcessId,Name,ExecutablePath,CommandLine | ConvertTo-Json -Compress");
        return r.ExitCode != 0 ? throw Unknown() : Match(r.Output, wanted, Winget.MachinePackages, Path.Combine(Path.GetDirectoryName(Winget.MachinePackages)!, "Links"), Environment.ProcessId);
    }

    static InvalidOperationException Unknown() => new("Windows did not say which programs are running");

    // json: the process list as PowerShell writes it, an object when there is only one.
    internal static IReadOnlyList<LockingProcess> Match(string json, IReadOnlyList<CliTool> tools, string packages, string links, int self)
    {
        JsonElement root;
        try { root = JsonDocument.Parse(json).RootElement; }
        catch (JsonException) { throw Unknown(); }
        var all = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToList() : [root];
        List<LockingProcess> found = [];
        foreach (var p in all)
        {
            if (p.ValueKind != JsonValueKind.Object || Text(p, "ProcessId") is not { } id || !int.TryParse(id, out var pid) || pid == self) continue;
            var name = Text(p, "Name") ?? "";
            var path = Text(p, "ExecutablePath");
            var line = Text(p, "CommandLine");
            if (tools.Any(t => Holds(t, name, path, line, packages, links))) found.Add(new LockingProcess(pid, name, line));
        }
        return found;
    }

    static bool Holds(CliTool tool, string name, string? path, string? line, string packages, string links)
    {
        var folder = Path.Combine(packages, tool.Winget + "_");
        var link = Path.Combine(links, tool.FileName);
        if (path is { Length: > 0 } && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) return true;
        if (line is not null && (line.Contains(folder, StringComparison.OrdinalIgnoreCase) || line.Contains(link, StringComparison.OrdinalIgnoreCase))) return true;
        // Windows tells nothing about where a process of another session runs from; by name, it is the one asked about.
        return string.IsNullOrEmpty(path) && name.Equals(tool.FileName, StringComparison.OrdinalIgnoreCase);
    }

    static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number ? value.ToString() : null;

    // Only a process that is still the one that was shown: a number is reused.
    public static void Stop(IEnumerable<LockingProcess> processes)
    {
        foreach (var p in processes)
        {
            try
            {
                using var process = Process.GetProcessById(p.Id);
                if (!process.ProcessName.Equals(Path.GetFileNameWithoutExtension(p.Name), StringComparison.OrdinalIgnoreCase)) continue;
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
            catch (ArgumentException) { }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                throw new InvalidOperationException($"Could not stop {p.Name} ({p.Id}): {e.Message}");
            }
        }
    }
}
