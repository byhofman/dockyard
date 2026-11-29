using System.Collections.Concurrent;

namespace Dockyard.Core;

// A tool's version comes from running it, which costs a process start, and on a machine with Defender scanning a new
// process up to a second. The answer holds as long as the file it came from is unchanged; a link, as winget makes, is
// followed to the file an upgrade replaces.
static class ExeVersions
{
    static readonly ConcurrentDictionary<string, (long Length, DateTime Written, Version? Version)> known = new(StringComparer.OrdinalIgnoreCase);

    public static async Task<Version?> Of(string path, Func<Task<string?>> output)
    {
        if (Stamp(path) is not { } stamp) return Updates.ParseVersion(await output());
        if (known.TryGetValue(stamp.File, out var seen) && seen.Length == stamp.Length && seen.Written == stamp.Written) return seen.Version;
        var version = Updates.ParseVersion(await output());
        known[stamp.File] = (stamp.Length, stamp.Written, version);
        return version;
    }

    static (string File, long Length, DateTime Written)? Stamp(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (file.LinkTarget is not null && file.ResolveLinkTarget(returnFinalTarget: true) is FileInfo target) file = target;
            return file.Exists ? (file.FullName, file.Length, file.LastWriteTimeUtc) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
