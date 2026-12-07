using System.Text.RegularExpressions;

namespace Dockyard.Kind;

// What a failed kind command says, from its stderr. kind ends with docker's own last words, which for a pull a registry
// turned down blame a password nobody typed: docker sends the login it saved for that registry with every pull, public
// images too, so one that went stale (#453) breaks them all until it is renewed or removed.
static partial class KindFailure
{
    public static string Message(string error, int exitCode)
    {
        var last = error.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        if (last is null) return $"kind exited with {exitCode}";
        var image = PulledImage().Match(error) is { Success: true } m ? m.Groups[1].Value : null;
        var registry = image is null ? null : Registry(image);
        var name = registry is null ? "Docker Hub" : registry;
        var logout = registry is null ? "docker logout" : $"docker logout {registry}";
        // Docker Hub's token service answers 429 to logins after too many failed ones, and then to this machine's pulls at all.
        if (error.Contains("too many failed login attempts", StringComparison.OrdinalIgnoreCase) || error.Contains("auth.docker.io/token: 429", StringComparison.Ordinal))
            return $"{name} takes no logins from this machine for a while: too many failed. docker keeps sending the login it saved " +
                $"for {name}, which {name} turns down. Sign in again (Registries in the dashboard, or docker login) or sign out ({logout}), " +
                $"wait a few minutes and try again. docker said: {Docker(last)}";
        if (error.Contains("incorrect username or password", StringComparison.OrdinalIgnoreCase))
            return $"{name} turned down the login docker saved for it, so {image ?? "the image"} could not be pulled; docker sends that " +
                $"login with every pull from {name}, public images too. Sign in again (Registries in the dashboard, or docker login), " +
                $"or sign out ({logout}) to pull public images without one. docker said: {Docker(last)}";
        return last;
    }

    // Null for Docker Hub: an image's first part is a registry only when it has a dot or a port, or is localhost.
    static string? Registry(string image)
    {
        var first = image.Split('/')[0];
        if (!image.Contains('/') || !(first.Contains('.') || first.Contains(':') || first == "localhost")) return null;
        return first is "docker.io" or "index.docker.io" or "registry-1.docker.io" ? null : first;
    }

    static string Docker(string line) => line.StartsWith("Command Output: ", StringComparison.Ordinal) ? line["Command Output: ".Length..] : line;

    [GeneratedRegex(@"docker pull (\S+?)(?:@sha256:[0-9a-f]+)?[""\s]")]
    private static partial Regex PulledImage();
}
