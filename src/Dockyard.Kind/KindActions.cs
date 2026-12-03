using Dockyard.Engine;

namespace Dockyard.Kind;

// What the dashboard does with kind, with the host's kubeconfig following along.
sealed class KindActions(string kind, string dockerContext, HostKubeconfig host)
{
    readonly string context = DockerContext.ForCli(dockerContext);

    ClusterShell Cluster(string name) => new(context, name);

    // The declared domains, for external-dns and cert-manager in the clusters this makes.
    public Func<string, Task<IReadOnlyList<DomainIssuer>>>? Declared { get; init; }

    async Task<IReadOnlyList<DomainIssuer>> DeclaredFor(string cluster, Action<string>? onLine)
    {
        if (Declared is null) return [];
        try { return await Declared(cluster); }
        catch (Exception e) when (e is InvalidOperationException or IOException)
        {
            onLine?.Invoke($"The declared domains were left out: {e.Message}");
            return [];
        }
    }

    async Task AddDomainIssuers(ClusterShell cluster, IReadOnlyList<DomainIssuer> declared, Action<string>? onLine)
    {
        foreach (var issuer in declared.Where(d => d.Pem is not null))
        {
            try { await CertManager.AddIssuer(cluster, issuer.Pem!, onLine, issuer.Domain); }
            catch (InvalidOperationException e) { onLine?.Invoke($"No ClusterIssuer for {issuer.Domain}: {e.Message}"); }
        }
    }

    // Returns the kubeconfig file the cluster's context went into.
    // Storage and add-ons go in once the cluster is in the kubeconfig, so one that fails leaves a cluster kubectl can reach.
    // A cluster with the load balancer publishes its Ingress names; its node image is its Kubernetes version's.
    public async Task<string> Create(string name, ClusterDefinition definition, string? helm, Func<string, Task<string>>? clusterCa, Action<string>? onLine)
    {
        var storage = definition.Storage;
        var addons = definition.AddonList;
        ClusterAddons.Require(addons);
        var publishNames = definition.LoadBalancer;
        var scratch = Directory.CreateTempSubdirectory("dockyard-kind-");
        try
        {
            var own = Path.Combine(scratch.FullName, "config");
            // The charts download while kind makes the nodes, which takes a minute or more anyway.
            var charts = addons.Concat(storage == ClusterStorage.Nfs ? [NfsStorage.Driver] : []).ToList();
            var prefetch = helm is not null && charts.Count > 0 ? ClusterAddons.Prefetch(helm, charts, Path.Combine(scratch.FullName, "helm"), onLine) : Task.CompletedTask;
            var config = Path.Combine(scratch.FullName, "cluster.yaml");
            await File.WriteAllTextAsync(config, definition.Yaml);
            try { Check(await KindCli.Run(kind, context, KindCli.Create(name, own, config, KindImages.For(definition.KubernetesVersion)), onLine)); }
            finally { await prefetch; }
            var text = await File.ReadAllTextAsync(own);
            var file = await Into(name, text, "was created");
            if (storage == ClusterStorage.HostFolder) await SharedStorage.Install(Cluster(name), onLine);
            if (storage == ClusterStorage.Nfs) await NfsStorage.Install(Cluster(name), own, helm, Path.Combine(scratch.FullName, "helm"), onLine);
            var declared = publishNames || addons.Contains(CertManager.Addon) ? await DeclaredFor(name, onLine) : [];
            if (publishNames)
            {
                try { await ExternalDns.Install(Cluster(name), onLine, declared.Select(d => d.Domain).ToList()); }
                catch (InvalidOperationException e) { onLine?.Invoke($"{e.Message}. The cluster works; its Ingress hosts under {name}.{DomainNames.Zone} still resolve."); }
            }
            for (var i = 0; i < addons.Count; i++)
                await ClusterAddons.Install(helm ?? throw new InvalidOperationException("Helm is not installed."), addons[i], own, name, Path.Combine(scratch.FullName, "helm"), onLine, $"{i + 1} of {addons.Count}");
            await AfterInstall(name, addons, addons, clusterCa, () => Task.FromResult(declared), onLine);
            return file;
        }
        finally { scratch.Delete(recursive: true); }
    }

    // A running cluster's add-ons changed: removed in reverse order, so nothing goes before what uses it, then added as at
    // creation, Headlamp's address and cert-manager's issuer with them.
    public async Task EditAddons(string name, IReadOnlyList<ClusterAddon> current, IReadOnlyList<ClusterAddon> wanted, NfsChange nfs, string helm,
        Func<string, Task<string>>? clusterCa, Action<string>? onLine)
    {
        ClusterAddons.Require(wanted);
        var scratch = Directory.CreateTempSubdirectory("dockyard-kind-");
        try
        {
            var own = Path.Combine(scratch.FullName, "config");
            await File.WriteAllTextAsync(own, await Kubeconfig(name));
            var added = ClusterAddons.All.Where(a => wanted.Contains(a) && !current.Contains(a)).ToList();
            await ClusterAddons.Prefetch(helm, added.Concat(nfs == NfsChange.Add ? [NfsStorage.Driver] : []), Path.Combine(scratch.FullName, "helm"), onLine);
            foreach (var addon in ClusterAddons.All.Reverse().Where(a => current.Contains(a) && !wanted.Contains(a)))
                await ClusterAddons.Uninstall(helm, addon, own, name, onLine);
            // NFS is a driver and a storage class, so it comes and goes on a running cluster.
            if (nfs == NfsChange.Remove) await NfsStorage.Remove(Cluster(name), own, helm, onLine);
            if (nfs == NfsChange.Add) await NfsStorage.Install(Cluster(name), own, helm, Path.Combine(scratch.FullName, "helm"), onLine);
            for (var i = 0; i < added.Count; i++)
                await ClusterAddons.Install(helm, added[i], own, name, Path.Combine(scratch.FullName, "helm"), onLine, $"{i + 1} of {added.Count}");
            await AfterInstall(name, added, wanted, clusterCa, () => DeclaredFor(name, onLine), onLine);
        }
        finally { scratch.Delete(recursive: true); }
    }

    // What follows the charts that went in, for Create and EditAddons alike.
    Task AfterInstall(string name, IReadOnlyList<ClusterAddon> added, IReadOnlyList<ClusterAddon> wanted, Func<string, Task<string>>? clusterCa,
        Func<Task<IReadOnlyList<DomainIssuer>>> declared, Action<string>? onLine) =>
        RunFollowUps(FollowUps(added, wanted, clusterCa is not null), async step =>
        {
            var cluster = Cluster(name);
            switch (step)
            {
                case AddonFollowUp.MetricsAlias: await VictoriaMetrics.Alias(cluster, onLine); break;
                case AddonFollowUp.ClusterIssuer: await CertManager.AddIssuer(cluster, await clusterCa!(name), onLine); break;
                case AddonFollowUp.DomainIssuers: await AddDomainIssuers(cluster, await declared(), onLine); break;
                case AddonFollowUp.HeadlampAddress: await Headlamp.Expose(cluster, tls: wanted.Contains(CertManager.Addon), onLine); break;
            }
        }, onLine);

    // In this order: the issuers are there before Headlamp's Ingress asks one for its certificate. Headlamp's address is
    // set again when cert-manager comes, so it gets https.
    internal static IReadOnlyList<AddonFollowUp> FollowUps(IReadOnlyList<ClusterAddon> added, IReadOnlyList<ClusterAddon> wanted, bool hasClusterCa) =>
    [
        .. added.Contains(VictoriaMetrics.Addon) ? [AddonFollowUp.MetricsAlias] : Array.Empty<AddonFollowUp>(),
        .. added.Contains(CertManager.Addon) && hasClusterCa ? [AddonFollowUp.ClusterIssuer] : Array.Empty<AddonFollowUp>(),
        .. added.Contains(CertManager.Addon) ? [AddonFollowUp.DomainIssuers] : Array.Empty<AddonFollowUp>(),
        .. wanted.Contains(Headlamp.Addon) && (added.Contains(Headlamp.Addon) || added.Contains(CertManager.Addon)) ? [AddonFollowUp.HeadlampAddress] : Array.Empty<AddonFollowUp>(),
    ];

    // The chart runs once Helm is done; a step after it that fails leaves it without an address or an issuer, which is
    // said, and the other steps and the rest of the create or edit go on.
    internal static async Task RunFollowUps(IReadOnlyList<AddonFollowUp> steps, Func<AddonFollowUp, Task> run, Action<string>? onLine)
    {
        foreach (var step in steps)
        {
            try { await run(step); }
            catch (InvalidOperationException e)
            {
                onLine?.Invoke(step switch
                {
                    AddonFollowUp.ClusterIssuer => $"cert-manager runs, without the {CertManager.IssuerName} ClusterIssuer: {e.Message}",
                    _ => e.Message,
                });
            }
        }
    }

    // What the cluster has now, not what Dockyard once put in: a chart removed with helm or kubectl is gone here too.
    public async Task<(List<ClusterAddon> Addons, bool Nfs)> Actual(string name, string helm)
    {
        var scratch = Directory.CreateTempSubdirectory("dockyard-kind-");
        try
        {
            var own = Path.Combine(scratch.FullName, "config");
            await File.WriteAllTextAsync(own, await Kubeconfig(name));
            var (exit, output, error) = await CliProcess.Run(helm, ["list", "--all-namespaces", "--output", "json", "--kubeconfig", own, "--kube-context", KindKubeconfig.Key(name)]);
            if (exit != 0) throw new InvalidOperationException($"Could not read the add-ons of {name}: {error.Trim()}");
            var releases = new HashSet<(string, string)>();
            foreach (var r in System.Text.Json.JsonDocument.Parse(output.Length > 0 ? output : "[]").RootElement.EnumerateArray())
                releases.Add((r.GetProperty("name").GetString() ?? "", r.GetProperty("namespace").GetString() ?? ""));
            var nfs = (await Cluster(name).Kubectl("get", "storageclass", NfsStorage.ClassName)).ExitCode == 0;
            return (ClusterAddons.All.Where(a => releases.Contains((a.Release, a.Namespace))).ToList(), nfs);
        }
        finally { scratch.Delete(recursive: true); }
    }

    public async Task Delete(string name, Action<string>? onLine = null)
    {
        var scratch = Directory.CreateTempSubdirectory("dockyard-kind-");
        try { Check(await KindCli.Run(kind, context, KindCli.Delete(name, Path.Combine(scratch.FullName, "config")), onLine)); }
        finally { scratch.Delete(recursive: true); }
        await ExternalDns.Forget(context, name);
        try { await Task.Run(() => host.Remove(name)); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"{name} was deleted, but its entries are still in the kubeconfig: {ex.Message}");
        }
    }

    // Copies images from the engine into every node, so pods can use them without a registry.
    public async Task Load(string name, IReadOnlyList<string> images, Action<string>? onLine = null) =>
        Check(await KindCli.Run(kind, context, KindCli.Load(name, images), onLine));

    // Kubernetes pulls an image tagged latest, or not tagged at all, on every start, and a loaded image is in no registry.
    public static string? PullPolicyNote(IEnumerable<string> images) =>
        images.Where(IsLatest).ToList() is { Count: > 0 } latest
            ? $"{string.Join(", ", latest)} {(latest.Count == 1 ? "is" : "are")} tagged latest, which Kubernetes pulls from a registry every time: give {(latest.Count == 1 ? "it" : "them")} a tag of {(latest.Count == 1 ? "its" : "their")} own, or set imagePullPolicy: IfNotPresent."
            : null;

    static bool IsLatest(string image)
    {
        if (image.Contains('@')) return false;
        var colon = image.LastIndexOf(':');
        return colon <= image.LastIndexOf('/') || image[(colon + 1)..] == "latest";
    }

    // Puts the cluster back in the kubeconfig if it went missing, and makes its context the current one.
    public async Task<string> UseContext(string name) => await Into(name, await Kubeconfig(name), "runs");

    public async Task<string> Kubeconfig(string name)
    {
        var result = await KindCli.Run(kind, context, KindCli.Kubeconfig(name));
        Check(result);
        return result.Output;
    }

    async Task<string> Into(string name, string kindKubeconfig, string state)
    {
        try { return await Task.Run(() => host.Add(name, kindKubeconfig)); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"{name} {state}, but the kubeconfig was left as it is: {ex.Message}");
        }
    }

    static void Check((int ExitCode, string Output, string Error) result)
    {
        if (result.ExitCode != 0)
            throw new InvalidOperationException(result.Error.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? $"kind exited with {result.ExitCode}");
    }
}
