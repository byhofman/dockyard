using Dockyard.Engine;

namespace Dockyard.Kind;

static class KindCli
{
    static string Exe => OperatingSystem.IsWindows() ? "kind.exe" : "kind";

    // Where the Dockyard source installs it on each system.
    public static string OwnPath(string home) => System.IO.Path.Combine(CliLocator.KnownDirs(home).First(), Exe);

    public static string? Locate() => CliLocator.Locate("kind");

    public static string? Find(Func<string, bool> exists, string? path, string home) => CliLocator.Find("kind", exists, path, home);

    // kind calls the docker CLI: it has to find the same one, and use the engine the dashboard shows.
    public static Dictionary<string, string> Environment(string context, string dockerCli, string? path)
    {
        var dir = System.IO.Path.GetDirectoryName(dockerCli);
        return new()
        {
            ["DOCKER_CONTEXT"] = DockerContext.ForCli(context),
            ["KIND_EXPERIMENTAL_PROVIDER"] = "docker",
            ["PATH"] = string.IsNullOrEmpty(dir) ? path ?? "" : dir + System.IO.Path.PathSeparator + path,
        };
    }

    // kind writes to a file of its own; HostKubeconfig puts the entries in the user's kubeconfig safely.
    public static string[] Create(string name, string kubeconfig, string? config = null, NodeImage? image = null) =>
    [
        "create", "cluster", "--name", name, "--kubeconfig", kubeconfig,
        .. config is null ? Array.Empty<string>() : ["--config", config],
        .. image is null ? Array.Empty<string>() : ["--image", image.Reference],
    ];

    // One control plane and this many workers, each mounting the shared folder when asked; without a config kind makes
    // the control plane alone.
    // The shared host folder on or off in a kind config: the same mounts Config gives each node.
    public static string WithSharedStorage(string yaml, bool on)
    {
        var text = yaml.Replace("\r\n", "\n").Replace(SharedStorage.NodeMounts, "");
        return on ? System.Text.RegularExpressions.Regex.Replace(text, @"(?m)^- role: \w+\n", m => m.Value + SharedStorage.NodeMounts) : text;
    }

    public static string Config(int workers, bool sharedStorage = false)
    {
        var mounts = sharedStorage ? SharedStorage.NodeMounts : "";
        return "kind: Cluster\napiVersion: kind.x-k8s.io/v1alpha4\nnodes:\n- role: control-plane\n" + mounts + string.Concat(Enumerable.Repeat("- role: worker\n" + mounts, workers));
    }
    public static string[] Delete(string name, string kubeconfig) => ["delete", "cluster", "--name", name, "--kubeconfig", kubeconfig];
    public static string[] Load(string name, IReadOnlyList<string> images) => ["load", "docker-image", "--name", name, .. images];
    public static string[] Kubeconfig(string name) => ["get", "kubeconfig", "--name", name];
    public static readonly string[] Clusters = ["get", "clusters"];

    // kind reports progress on stderr.
    public static Task<(int ExitCode, string Output, string Error)> Run(string kind, string context, IReadOnlyList<string> args, Action<string>? onLine = null) =>
        CliProcess.Run(kind, args, environment: Environment(context, DockerCli.Path(), System.Environment.GetEnvironmentVariable("PATH")), onErrorLine: onLine);
}
