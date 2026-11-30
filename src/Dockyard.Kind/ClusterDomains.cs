namespace Dockyard.Kind;

// A declared domain as a cluster gets it: the name for external-dns, and for cert-manager a CA below the domain's root, as
// DockyardSetup.ClusterCa gives one (null when the root's key cannot be read now).
public sealed record DomainIssuer(string Domain, string? Pem);

// Running clusters follow a domain declared or removed: external-dns publishes to what is declared now, and a cluster with
// cert-manager gets an issuer per domain. A cluster that is stopped then catches up when it is made again.
static class ClusterDomains
{
    public static async Task<IReadOnlyList<string>> Running(string context)
    {
        var (exit, output, _) = await SharedStorage.Docker(["--context", context, "ps", "--filter", "label=io.x-k8s.kind.role=control-plane",
            "--filter", "status=running", "--format", $"{{{{.Label \"{KindLabels.Cluster}\"}}}}"]);
        return exit != 0 ? [] : output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
    }

    static async Task<bool> HasNamespace(string context, string cluster, string ns) =>
        (await SharedStorage.Docker(["--context", context, "exec", cluster + "-control-plane", "kubectl", "--kubeconfig", SharedStorage.AdminConfig,
            "get", "namespace", ns])).ExitCode == 0;

    public static async Task Apply(string context, string cluster, IReadOnlyList<DomainIssuer> declared, IReadOnlyList<string> removed, Action<string>? onLine)
    {
        if (await HasNamespace(context, cluster, ExternalDns.Namespace))
            await ExternalDns.Install(context, cluster, onLine, declared.Select(d => d.Domain).ToList());
        if (!await HasNamespace(context, cluster, CertManager.Addon.Namespace)) return;
        foreach (var domain in removed) await CertManager.RemoveIssuer(context, cluster, domain);
        foreach (var issuer in declared)
        {
            if (issuer.Pem is null) onLine?.Invoke($"No ClusterIssuer for {issuer.Domain}: its certificate authority's key could not be read");
            else await CertManager.AddIssuer(context, cluster, issuer.Pem, onLine, issuer.Domain);
        }
    }

    // Every running cluster, each on its own: one that fails says so and the others still follow.
    public static async Task ApplyToRunning(string context, Func<string, Task<IReadOnlyList<DomainIssuer>>> declared, IReadOnlyList<string> removed, Action<string>? onLine)
    {
        foreach (var cluster in await Running(context))
        {
            try { await Apply(context, cluster, await declared(cluster), removed, onLine); }
            catch (InvalidOperationException e) { onLine?.Invoke($"{cluster}: {e.Message}"); }
        }
    }
}
