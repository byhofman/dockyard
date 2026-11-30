using System.Diagnostics;

namespace Dockyard.Kind;

// A cluster's API and its nodes' files through docker exec: kubectl with the admin config on the control plane, tar in a
// node. Nothing on this computer needs kubectl, nor a route to the cluster.
sealed class ClusterShell(string context, string cluster)
{
    public string ControlPlane => cluster + "-control-plane";

    // A script on a node, with its arguments passed as arguments, never inside it.
    public Task<(int ExitCode, string Output, string Error)> Script(string node, string script, IReadOnlyList<string>? args = null, string? input = null) =>
        Run(["--context", context, "exec", "-i", node, "sh", "-c", script, "sh", .. args ?? []], input is null ? null : new MemoryStream(System.Text.Encoding.UTF8.GetBytes(input)));

    public Task<(int ExitCode, string Output, string Error)> Kubectl(params string[] args) =>
        Run(["--context", context, "exec", ControlPlane, "kubectl", "--kubeconfig", SharedStorage.AdminConfig, .. args]);

    // The nodes as kind names them, which are also their Kubernetes node names; the load balancer of a multi-node control
    // plane is no node.
    public async Task<IReadOnlyList<string>> Nodes()
    {
        var (exit, output, error) = await Run(["--context", context, "ps", "-a", "--filter", $"label={KindLabels.Cluster}={cluster}",
            "--format", "{{.Names}}\t{{.Label \"io.x-k8s.kind.role\"}}"]);
        if (exit != 0) throw new InvalidOperationException($"Could not list the nodes of {cluster}: {error.Trim()}");
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.Split('\t'))
            .Where(p => p.ElementAtOrDefault(1) != "external-load-balancer").Select(p => p[0]).ToList();
    }

    // Owners and modes go along: a database refuses a data folder whose mode changed.
    public async Task ReadFolder(string node, string path, string file)
    {
        await using var output = File.Create(file);
        var (exit, _, error) = await Run(["--context", context, "exec", node, "tar", "-C", path, "-cf", "-", "."], output: output);
        if (exit != 0) throw new InvalidOperationException($"Could not copy {path} out of {node}: {error.Trim()}");
    }

    public async Task WriteFolder(string node, string path, string file)
    {
        await using var input = File.OpenRead(file);
        var (exit, _, error) = await Run(["--context", context, "exec", "-i", node, "sh", "-c", "mkdir -p \"$1\" && tar -C \"$1\" -xpf -", "sh", path], input);
        if (exit != 0) throw new InvalidOperationException($"Could not copy {path} back into {node}: {error.Trim()}");
    }

    // Through tar on exec rather than docker cp, which writes below a node's /tmp, a tmpfs, where no process sees it.
    public async Task CopyIn(string folder, string node, string path)
    {
        using var tar = new MemoryStream();
        await System.Formats.Tar.TarFile.CreateFromDirectoryAsync(folder, tar, includeBaseDirectory: false);
        tar.Position = 0;
        var (exit, _, error) = await Run(["--context", context, "exec", "-i", node, "sh", "-c", "rm -rf \"$1\" && mkdir -p \"$1\" && tar -C \"$1\" -xf -", "sh", path], tar);
        if (exit != 0) throw new InvalidOperationException($"Could not copy {folder} into {node}: {error.Trim()}");
    }

    static async Task<(int ExitCode, string Output, string Error)> Run(IReadOnlyList<string> args, Stream? input = null, Stream? output = null)
    {
        var psi = new ProcessStartInfo(DockerCli.Path())
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = input is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = output is null ? System.Text.Encoding.UTF8 : null,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start docker");
        var error = process.StandardError.ReadToEndAsync();
        var text = output is null ? process.StandardOutput.ReadToEndAsync() : Task.FromResult("");
        var copied = output is null ? Task.CompletedTask : process.StandardOutput.BaseStream.CopyToAsync(output);
        if (input is not null)
        {
            await input.CopyToAsync(process.StandardInput.BaseStream);
            process.StandardInput.Close();
        }
        await copied;
        await process.WaitForExitAsync();
        return (process.ExitCode, await text, await error);
    }
}
