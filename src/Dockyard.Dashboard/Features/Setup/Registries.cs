using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Kind;

namespace Dockyard.Dashboard.Features.Setup;

sealed record RegistryLogin(string Server, string? Username)
{
    public string Title => Registries.IsDockerHub(Server) ? "Docker Hub" : Server;
}

interface IRegistries
{
    Task<IReadOnlyList<RegistryLogin>> List();
    Task Login(string? server, string username, string password);
    Task Logout(string server);
}

// docker's own logins, so that what the dashboard does is what docker login does on the command line: config.json names the
// registries, and the credential store or the auths entry the user names. Secrets are only ever written to docker's stdin.
sealed class Registries : IRegistries
{
    public const string DockerHub = "https://index.docker.io/v1/";

    public static string ConfigFile =>
        Path.Combine(Environment.GetEnvironmentVariable("DOCKER_CONFIG") is { Length: > 0 } dir ? dir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".docker"), "config.json");

    public static bool IsDockerHub(string server) => Host(server) is "index.docker.io" or "docker.io" or "registry-1.docker.io";

    static string Host(string server)
    {
        var host = server.Contains("://", StringComparison.Ordinal) ? server[(server.IndexOf("://", StringComparison.Ordinal) + 3)..] : server;
        return host.Split('/')[0].ToLowerInvariant();
    }

    public async Task<IReadOnlyList<RegistryLogin>> List()
    {
        var file = ConfigFile;
        if (!File.Exists(file)) return [];
        var json = await File.ReadAllTextAsync(file);
        return await Task.Run(() => Parse(json, StoreList));
    }

    // storeList: a credential helper's servers with their user names, null when it cannot say.
    internal static IReadOnlyList<RegistryLogin> Parse(string json, Func<string, IReadOnlyDictionary<string, string>?> storeList)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = doc.RootElement;
        var found = new Dictionary<string, RegistryLogin>();
        Dictionary<string, IReadOnlyDictionary<string, string>?> stores = [];
        IReadOnlyDictionary<string, string>? Store(string name) =>
            stores.TryGetValue(name, out var known) ? known : stores[name] = storeList(name);
        void Add(string server, string? user)
        {
            var key = Host(server);
            if (found.TryGetValue(key, out var seen) && seen.Username is not null) return;
            found[key] = new RegistryLogin(seen?.Server ?? server, user ?? seen?.Username);
        }
        string? UserIn(IReadOnlyDictionary<string, string>? users, string server) =>
            users?.FirstOrDefault(u => Host(u.Key) == Host(server)).Value;

        var defaultStore = root.TryGetProperty("credsStore", out var cs) && cs.ValueKind == JsonValueKind.String ? cs.GetString() : null;
        var helpers = root.TryGetProperty("credHelpers", out var ch) && ch.ValueKind == JsonValueKind.Object
            ? ch.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String).ToDictionary(p => p.Name, p => p.Value.GetString()!)
            : [];

        if (root.TryGetProperty("auths", out var auths) && auths.ValueKind == JsonValueKind.Object)
            foreach (var entry in auths.EnumerateObject())
            {
                var user = UserOf(entry.Value);
                if (user is null && !helpers.ContainsKey(entry.Name) && defaultStore is { } store) user = UserIn(Store(store), entry.Name);
                Add(entry.Name, user);
            }
        foreach (var (server, helper) in helpers) Add(server, UserIn(Store(helper), server));
        if (defaultStore is { } all && Store(all) is { } users)
            foreach (var (server, user) in users) Add(server, user);

        return [.. found.Values.OrderBy(r => !IsDockerHub(r.Server)).ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase)];
    }

    // An auths entry without a store holds user:password in base64; only the user is kept.
    static string? UserOf(JsonElement entry)
    {
        if (entry.ValueKind != JsonValueKind.Object) return null;
        if (entry.TryGetProperty("username", out var name) && name.ValueKind == JsonValueKind.String) return name.GetString();
        if (!entry.TryGetProperty("auth", out var auth) || auth.ValueKind != JsonValueKind.String) return null;
        try
        {
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(auth.GetString()!));
            return text.IndexOf(':') is var colon and > 0 ? text[..colon] : null;
        }
        catch (FormatException) { return null; }
    }

    // docker-credential-<name> list answers with servers and user names only.
    static IReadOnlyDictionary<string, string>? StoreList(string name)
    {
        var exe = $"docker-credential-{name}" + (OperatingSystem.IsWindows() ? ".exe" : "");
        var beside = Path.GetDirectoryName(DockerCli.Path()) is { Length: > 0 } dir ? Path.Combine(dir, exe) : null;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(beside is not null && File.Exists(beside) ? beside : exe, "list")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(10_000))
            {
                process.Kill();
                return null;
            }
            return process.ExitCode == 0 ? JsonSerializer.Deserialize(output.Result, DashboardJson.Default.DictionaryStringString) : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or JsonException or InvalidOperationException) { return null; }
    }

    public async Task Login(string? server, string username, string password)
    {
        string[] args = ["login", .. string.IsNullOrWhiteSpace(server) ? Array.Empty<string>() : [server.Trim()], "--username", username, "--password-stdin"];
        var (exit, output) = await CliRunner.Capture(args, password, CancellationToken.None);
        if (exit != 0) throw new InvalidOperationException(Message(output, "docker login failed"));
    }

    public async Task Logout(string server)
    {
        var (exit, output, error) = await CliRunner.Output(["logout", server]);
        if (exit != 0) throw new InvalidOperationException(Message(error + output, "docker logout failed"));
    }

    // docker's own words, without the warning it prints about where the credential went.
    internal static string Message(string output, string fallback)
    {
        var lines = output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => !l.StartsWith("WARNING!", StringComparison.Ordinal) && !l.StartsWith("Configure a credential helper", StringComparison.Ordinal)
                && !l.StartsWith("https://docs.docker.com/", StringComparison.Ordinal))
            .ToList();
        return lines.Count == 0 ? fallback : string.Join(" ", lines);
    }
}
