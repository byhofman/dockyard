using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Parts.Files;

// Paths on this computer in a value. A path may hold spaces and a value may be a list (Compose joins config_files with
// commas, Windows lists take semicolons), so a path is the whole value or a whole entry of it, with at most a name= in
// front, and never a guess inside free text. Like HostFolder, only paths of plain segments count.
static class HostPaths
{
    public static readonly string[] ComposeLabels =
        ["com.docker.compose.project.working_dir", "com.docker.compose.project.config_files", "com.docker.compose.project.environment_file"];

    static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    // Kinds of file Windows runs, installs or follows when opened, beyond the ones PATHEXT names.
    static readonly string[] WindowsRuns =
    [
        ".com", ".exe", ".bat", ".cmd", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".ws", ".wsc", ".sct", ".msc", ".ps1", ".psm1", ".psd1",
        ".py", ".pyw", ".lnk", ".url", ".website", ".scf", ".pif", ".scr", ".hta", ".cpl", ".inf", ".reg", ".msi", ".msp", ".mst", ".jar",
        ".application", ".appref-ms", ".appx", ".appxbundle", ".msix", ".msixbundle", ".settingcontent-ms", ".library-ms", ".diagcab",
        ".xbap", ".gadget", ".chm", ".shb", ".shs", ".mde", ".mda", ".accde", ".ade", ".adp", ".sys", ".dll", ".ocx",
    ];

    // Kinds `open` on a Mac and xdg-open run, install or launch rather than show.
    static readonly string[] UnixRuns = [".app", ".command", ".tool", ".terminal", ".workflow", ".action", ".pkg", ".mpkg", ".prefpane", ".saver", ".desktop", ".appimage", ".jar", ".dmg"];

    public static IReadOnlyList<PathLinks.Span> Find(string value, HostOs host)
    {
        List<PathLinks.Span> spans = [];
        if (Entry(value, 0, value.Length, host) is { } whole) spans.Add(whole);
        char[] separators = host == HostOs.Windows ? [',', ';'] : [','];
        if (value.IndexOfAny(separators) < 0) return spans;
        var start = 0;
        for (var i = 0; i <= value.Length; i++)
        {
            if (i < value.Length && Array.IndexOf(separators, value[i]) < 0) continue;
            if (Entry(value, start, i, host) is { } entry && entry != spans.FirstOrDefault()) spans.Add(entry);
            start = i + 1;
        }
        return spans;
    }

    static PathLinks.Span? Entry(string value, int start, int end, HostOs host)
    {
        while (start < end && (char.IsWhiteSpace(value[start]) || value[start] is '"' or '\'')) start++;
        while (end > start && (char.IsWhiteSpace(value[end - 1]) || value[end - 1] is '"' or '\'')) end--;
        if (Valid(value[start..end], host) is { } path) return new PathLinks.Span(start, path.Length, path);
        var eq = value.IndexOf('=', start, end - start);
        return eq < 0 || Valid(value[(eq + 1)..end], host) is not { } named ? null : new PathLinks.Span(eq + 1, named.Length, named);
    }

    static string? Valid(string text, HostOs host)
    {
        if (host == HostOs.Windows)
        {
            var path = text.Length > 3 ? text.TrimEnd('\\') : text;
            return path.Length >= 3 && HostFolder.IsWindowsPath(path) ? path : null;
        }
        var posix = text.Length > 1 ? text.TrimEnd('/') : text;
        return posix.Length > 1 && HostFolder.IsLinuxPath(posix) ? posix : null;
    }

    // What a path is on this computer, or null when it is not there.
    public static HostItem? Stat(string path)
    {
        if (Directory.Exists(path)) return !OperatingSystem.IsWindows() && Runs(path) ? HostItem.Program : HostItem.Folder;
        if (!File.Exists(path)) return null;
        return Runs(path) || Executable(path) ? HostItem.Program : HostItem.File;
    }

    static bool Runs(string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Length == 0) return false;
        if (!OperatingSystem.IsWindows()) return UnixRuns.Contains(extension, StringComparer.OrdinalIgnoreCase);
        var pathExt = (Environment.GetEnvironmentVariable("PATHEXT") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return WindowsRuns.Concat(pathExt).Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    static bool Executable(string path)
    {
        if (OperatingSystem.IsWindows()) return false;
        try { return (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    // A network drive that is gone can keep a check waiting; that path is left out and the others are not held up.
    public static async Task<IReadOnlyDictionary<string, HostItem>> FindAsync(Func<string, HostItem?> stat, IEnumerable<string> paths, CancellationToken ct)
    {
        var checks = paths.Distinct(StringComparer.Ordinal).Take(PathLinks.MaxPaths).Select(async path =>
        {
            try { return (path, await Task.Run(() => stat(path), ct).WaitAsync(Wait, ct)); }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { return (path, (HostItem?)null); }
        });
        var found = new Dictionary<string, HostItem>(StringComparer.Ordinal);
        foreach (var (path, item) in await Task.WhenAll(checks))
            if (item is { } what) found[path] = what;
        return found;
    }
}
