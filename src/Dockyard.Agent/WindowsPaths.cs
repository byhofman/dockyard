namespace Dockyard.Agent;

// A Windows docker CLI asks for bind mounts by Windows path (docker run -v C:\src:/src, Compose without
// COMPOSE_CONVERT_WINDOWS_PATHS), which the Linux engine cannot use. As Docker Desktop does, such a path becomes /c/src,
// which the engine links to /mnt/c. Only the requests from Windows pass through here.
static class WindowsPaths
{
    public static string? ToLinux(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/'
            ? $"/{char.ToLowerInvariant(path[0])}/{path[3..].Replace('\\', '/')}".TrimEnd('/') is { Length: > 0 } p && p != $"/{char.ToLowerInvariant(path[0])}" ? p : $"/{char.ToLowerInvariant(path[0])}"
            : null;
}
