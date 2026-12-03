using Dockyard.Engine;

namespace Dockyard.Kind;

// A cluster's API and its nodes' files through docker exec: kubectl with the admin config on the control plane, tar in a
// node. Nothing on this computer needs kubectl, nor a route to the cluster. The only way Dockyard reaches a cluster's
// kubectl.
sealed class ClusterShell(string context, string cluster)
{
    public const string AdminConfig = "/etc/kubernetes/admin.conf";

    public string Context { get; } = DockerContext.ForCli(context);
    public string Name => cluster;

    public static string ControlPlaneOf(string cluster) => cluster + "-control-plane";

    public string ControlPlane => ControlPlaneOf(cluster);

    public string[] KubectlArgs(params IReadOnlyList<string> args) =>
        ["--context", Context, "exec", ControlPlane, "kubectl", "--kubeconfig", AdminConfig, .. args];

    // The manifest goes to the script as an argument, never inside it.
    public string[] ApplyArgs(string manifest) =>
        ["--context", Context, "exec", ControlPlane, "sh", "-c", $"printf '%s' \"$1\" | kubectl --kubeconfig {AdminConfig} apply -f -", "sh", manifest];

    public Task<(int ExitCode, string Output, string Error)> Kubectl(params IReadOnlyList<string> args) => Run(KubectlArgs(args));

    public Task<(int ExitCode, string Output, string Error)> Apply(string manifest) => Run(ApplyArgs(manifest));

    // A script on the control plane in which k is kubectl as the cluster's admin.
    public Task<(int ExitCode, string Output, string Error)> KubectlScript(string script, IReadOnlyList<string>? args = null, string? input = null) =>
        Script(ControlPlane, $"k() {{ kubectl --kubeconfig {AdminConfig} \"$@\"; }}\n" + script.ReplaceLineEndings("\n"), args, input);

    // A script on a node, with its arguments passed as arguments, never inside it.
    public Task<(int ExitCode, string Output, string Error)> Script(string node, string script, IReadOnlyList<string>? args = null, string? input = null) =>
        Run(["--context", Context, "exec", "-i", node, "sh", "-c", script, "sh", .. args ?? []], input is null ? null : new MemoryStream(System.Text.Encoding.UTF8.GetBytes(input)));
    // The nodes as kind names them, which are also their Kubernetes node names; the load balancer of a multi-node control
    // plane is no node.
    public async Task<IReadOnlyList<string>> Nodes()
    {
        var (exit, output, error) = await Run(["--context", Context, "ps", "-a", "--filter", $"label={KindLabels.Cluster}={cluster}",
            "--format", "{{.Names}}\t{{.Label \"io.x-k8s.kind.role\"}}"]);
        if (exit != 0) throw new InvalidOperationException($"Could not list the nodes of {cluster}: {error.Trim()}");
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.Split('\t'))
            .Where(p => p.ElementAtOrDefault(1) != "external-load-balancer").Select(p => p[0]).ToList();
    }

    // Owners and modes go along: a database refuses a data folder whose mode changed.
    public async Task ReadFolder(string node, string path, string file)
    {
        await using var output = File.Create(file);
        var (exit, _, error) = await Run(["--context", Context, "exec", node, "tar", "-C", path, "-cf", "-", "."], output: output);
        if (exit != 0) throw new InvalidOperationException($"Could not copy {path} out of {node}: {error.Trim()}");
    }

    public async Task WriteFolder(string node, string path, string file)
    {
        await using var input = File.OpenRead(file);
        var (exit, _, error) = await Run(["--context", Context, "exec", "-i", node, "sh", "-c", "mkdir -p \"$1\" && tar -C \"$1\" -xpf -", "sh", path], input);
        if (exit != 0) throw new InvalidOperationException($"Could not copy {path} back into {node}: {error.Trim()}");
    }

    // Through tar on exec rather than docker cp, which writes below a node's /tmp, a tmpfs, where no process sees it.
    public async Task CopyIn(string folder, string node, string path)
    {
        using var tar = new MemoryStream();
        await System.Formats.Tar.TarFile.CreateFromDirectoryAsync(folder, tar, includeBaseDirectory: false);
        tar.Position = 0;
        var (exit, _, error) = await Run(["--context", Context, "exec", "-i", node, "sh", "-c", "rm -rf \"$1\" && mkdir -p \"$1\" && tar -C \"$1\" -xf -", "sh", path], tar);
        if (exit != 0) throw new InvalidOperationException($"Could not copy {folder} into {node}: {error.Trim()}");
    }

    static Task<(int ExitCode, string Output, string Error)> Run(IReadOnlyList<string> args, Stream? input = null, Stream? output = null) =>
        DockerCommand.Run(args, input, output);
}
