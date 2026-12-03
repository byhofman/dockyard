using Dockyard.Engine;

namespace Dockyard.Dashboard.Parts.Files;

// Which of some paths are there in a container, and which of those are folders: one HEAD on the archive API each, a few
// at a time, so a stopped container answers too and nothing is read. A link counts as what it points to.
static class PathProbe
{
    const int AtOnce = 6;

    public static async Task<IReadOnlyDictionary<string, bool>> FoldersAsync(Func<string, CancellationToken, Task<PathStat?>> stat, IEnumerable<string> paths, CancellationToken ct)
    {
        var found = new Dictionary<string, bool>(StringComparer.Ordinal);
        var options = new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = ct };
        await Parallel.ForEachAsync(paths.Distinct(StringComparer.Ordinal).Take(PathLinks.MaxPaths), options, async (path, token) =>
        {
            if (await Folder(stat, path, token) is not { } isFolder) return;
            lock (found) found[path] = isFolder;
        });
        return found;
    }

    static async Task<bool?> Folder(Func<string, CancellationToken, Task<PathStat?>> stat, string path, CancellationToken ct)
    {
        try
        {
            if (await stat(path, ct) is not { } found) return null;
            if (!found.IsLink) return found.IsDirectory;
            return found.LinkTarget is { } target && target.StartsWith('/') && await stat(target, ct) is { } pointed ? pointed.IsDirectory : null;
        }
        // A path the engine cannot stat, as in a running Hyper-V container, is no link; the others are still asked.
        catch (Exception e) when (e is DockerException or FormatException or System.Text.Json.JsonException or InvalidOperationException) { return null; }
    }
}
