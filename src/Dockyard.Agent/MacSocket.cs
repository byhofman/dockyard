using Dockyard.Engine;

namespace Dockyard.Agent;

// On the Mac the engine's socket is ~/.dockyard/docker.sock, served by dockyard-host, and tools that run a container with
// the socket mounted (Testcontainers' Ryuk, `docker run -v $DOCKER_HOST_PATH:/var/run/docker.sock`) ask for that path.
// The VM sees the Mac's /Users over virtiofs, which cannot stat a socket, so dockerd refused such a mount with
// "operation not supported", and a socket of the Mac's would not reach dockerd anyway. It becomes dockerd's own socket in
// the VM; a link to it (~/.docker/run/docker.sock) does too.
static class MacSocket
{
    const string Suffix = "/.dockyard/" + EngineEndpoints.MacEngineSocketName;
    const int MaxLinks = 8;

    public static string? ToEngine(string path) => ToEngine(path, ReadLink);

    public static string? ToEngine(string path, Func<string, string?> readLink)
    {
        for (var hop = 0; hop <= MaxLinks; hop++)
        {
            if (path.EndsWith(Suffix, StringComparison.Ordinal)) return EngineEndpoints.EngineSocket;
            if (!path.StartsWith('/') || readLink(path) is not { } target) return null;
            path = target.StartsWith('/') ? target : $"{path[..path.LastIndexOf('/')]}/{target}";
        }
        return null;
    }

    static string? ReadLink(string path)
    {
        try { return new FileInfo(path).LinkTarget; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
