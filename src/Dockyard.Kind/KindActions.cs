namespace Dockyard.Kind;

// What the dashboard does with kind, with the host's kubeconfig following along.
sealed class KindActions(string kind, string dockerContext, HostKubeconfig host)
{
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

    async Task AddDomainIssuers(string context, string name, IReadOnlyList<DomainIssuer> declared, Action<string>? onLine)
    {
        foreach (var issuer in declared.Where(d => d.Pem is not null))
        {
            try { await CertManager.AddIssuer(context, name, issuer.Pem!, onLine, issuer.Domain); }
            catch (InvalidOperationException e) { onLine?.Invoke($"No ClusterIssuer for {issuer.Domain}: {e.Message}"); }
        }
    }

    // Returns the kubeconfig file the cluster's context went into.
    // Storage and add-ons go in once the cluster is in the kubeconfig, so one that fails leaves a cluster kubectl can reach.
    public async Task<string> Create(string name, Action<string>? onLine = null, int workers = 0, ClusterStorage storage = ClusterStorage.None,
        IReadOnlyList<ClusterAddon>? addons = null, string? helm = null, string? definition = null, bool publishNames = false,
        Func<string, Task<string>>? clusterCa = null, NodeImage? image = null)
    {
        var scratch = Directory.CreateTempSubdirectory("dockyard-kind-");
        try
        {
            var own = Path.Combine(scratch.FullName, "config");
            // The charts download while kind makes the nodes, which takes a minute or more anyway.
            var charts = (addons ?? []).Concat(storage == ClusterStorage.Nfs ? [NfsStorage.Driver] : []).ToList();
            var prefetch = helm is not null && charts.Count > 0 ? ClusterAddons.Prefetch(helm, charts, Path.Combine(scratch.FullName, "helm"), onLine) : Task.CompletedTask;
            string? config = null;
            if (definition is not null || workers > 0 || storage == ClusterStorage.HostFolder)
            {
                config = Path.Combine(scratch.FullName, "cluster.yaml");
                await File.WriteAllTextAsync(config, definition ?? KindCli.Config(workers, storage == ClusterStorage.HostFolder));
            }
            try { Check(await KindCli.Run(kind, dockerContext, KindCli.Create(name, own, config, image), onLine)); }
            finally { await prefetch; }
            var text = await File.ReadAllTextAsync(own);
            var file = await Into(name, text, "was created");
            if (storage == ClusterStorage.HostFolder) await SharedStorage.Install(dockerContext.Length > 0 ? dockerContext : "default", name, onLine);
            if (storage == ClusterStorage.Nfs) await NfsStorage.Install(dockerContext.Length > 0 ? dockerContext : "default", name, own, helm, Path.Combine(scratch.FullName, "helm"), onLine);
            var declared = publishNames || addons?.Contains(CertManager.Addon) == true ? await DeclaredFor(name, onLine) : [];
            if (publishNames)
            {
                try { await ExternalDns.Install(dockerContext.Length > 0 ? dockerContext : "default", name, onLine, declared.Select(d => d.Domain).ToList()); }
                catch (InvalidOperationException e) { onLine?.Invoke($"{e.Message}. The cluster works; its Ingress hosts under {name}.{ExternalDns.Zone} still resolve."); }
            }
            var list = addons ?? [];
            for (var i = 0; i < list.Count; i++)
                await ClusterAddons.Install(helm ?? throw new InvalidOperationException("Helm is not installed."), list[i], own, name, Path.Combine(scratch.FullName, "helm"), onLine, $"{i + 1} of {list.Count}");
            if (addons?.Contains(VictoriaMetrics.Addon) == true) await VictoriaMetrics.Alias(dockerContext.Length > 0 ? dockerContext : "default", name, onLine);
            if (addons?.Contains(Headlamp.Addon) == true)
            {
                try { await Headlamp.Expose(dockerContext.Length > 0 ? dockerContext : "default", name, tls: addons.Contains(CertManager.Addon), onLine); }
                catch (InvalidOperationException e) { onLine?.Invoke(e.Message); }
            }
            if (addons?.Contains(CertManager.Addon) == true && clusterCa is not null)
            {
                try { await CertManager.AddIssuer(dockerContext.Length > 0 ? dockerContext : "default", name, await clusterCa(name), onLine); }
                catch (InvalidOperationException e) { onLine?.Invoke($"cert-manager runs, without the {CertManager.IssuerName} ClusterIssuer: {e.Message}"); }
            }
            if (addons?.Contains(CertManager.Addon) == true) await AddDomainIssuers(dockerContext.Length > 0 ? dockerContext : "default", name, declared, onLine);
            return file;
        }
        finally { scratch.Delete(recursive: true); }
    }

    // A running cluster's add-ons changed: removed in reverse order, so nothing goes before what uses it, then added as at
    // creation, Headlamp's address and cert-manager's issuer with them.
    public async Task EditAddons(string name, IReadOnlyList<ClusterAddon> current, IReadOnlyList<ClusterAddon> wanted, string helm,
        Func<string, Task<string>>? clusterCa, Action<string>? onLine, bool? nfs = null)
    {
        var scratch = Directory.CreateTempSubdirectory("dockyard-kind-");
        try
        {
            var own = Path.Combine(scratch.FullName, "config");
            await File.WriteAllTextAsync(own, await Kubeconfig(name));
            var context = dockerContext.Length > 0 ? dockerContext : "default";
            var added = ClusterAddons.All.Where(a => wanted.Contains(a) && !current.Contains(a)).ToList();
            await ClusterAddons.Prefetch(helm, added.Concat(nfs == true ? [NfsStorage.Driver] : []), Path.Combine(scratch.FullName, "helm"), onLine);
            foreach (var addon in ClusterAddons.All.Reverse().Where(a => current.Contains(a) && !wanted.Contains(a)))
                await ClusterAddons.Uninstall(helm, addon, own, name, onLine);
            // NFS is a driver and a storage class, so it comes and goes on a running cluster; claims on it stay, and the
            // dockyard-nfs server keeps the files.
            if (nfs == false)
            {
                await ClusterAddons.Uninstall(helm, NfsStorage.Driver, own, name, onLine);
                await SharedStorage.Docker(["--context", context, "exec", name + "-control-plane", "kubectl", "--kubeconfig", SharedStorage.AdminConfig,
                    "delete", "storageclass", NfsStorage.ClassName, "--ignore-not-found"]);
                await SharedStorage.KindDefault(context, name, isDefault: true);
            }
            if (nfs == true) await NfsStorage.Install(context, name, own, helm, Path.Combine(scratch.FullName, "helm"), onLine);
            for (var i = 0; i < added.Count; i++)
                await ClusterAddons.Install(helm, added[i], own, name, Path.Combine(scratch.FullName, "helm"), onLine, $"{i + 1} of {added.Count}");
            if (added.Contains(VictoriaMetrics.Addon)) await VictoriaMetrics.Alias(context, name, onLine);
            if (added.Contains(CertManager.Addon) && clusterCa is not null)
                await CertManager.AddIssuer(context, name, await clusterCa(name), onLine);
            if (added.Contains(CertManager.Addon)) await AddDomainIssuers(context, name, await DeclaredFor(name, onLine), onLine);
            if (wanted.Contains(Headlamp.Addon) && (added.Contains(Headlamp.Addon) || added.Contains(CertManager.Addon)))
                await Headlamp.Expose(context, name, tls: wanted.Contains(CertManager.Addon), onLine);
        }
        finally { scratch.Delete(recursive: true); }
    }

    // What the cluster has now, not what Dockyard once put in: a chart removed with helm or kubectl is gone here too.
    public async Task<(List<ClusterAddon> Addons, bool Nfs)> Actual(string name, string helm)
    {
        var scratch = Directory.CreateTempSubdirectory("dockyard-kind-");
        try
        {
            var own = Path.Combine(scratch.FullName, "config");
            await File.WriteAllTextAsync(own, await Kubeconfig(name));
            var psi = new System.Diagnostics.ProcessStartInfo(helm) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in new[] { "list", "--all-namespaces", "--output", "json", "--kubeconfig", own, "--kube-context", KindKubeconfig.Key(name) }) psi.ArgumentList.Add(a);
            using var process = System.Diagnostics.Process.Start(psi) ?? throw new InvalidOperationException("Could not start helm");
            var output = await process.StandardOutput.ReadToEndAsync();
            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) throw new InvalidOperationException($"Could not read the add-ons of {name}: {error.Trim()}");
            var releases = new HashSet<(string, string)>();
            foreach (var r in System.Text.Json.JsonDocument.Parse(output.Length > 0 ? output : "[]").RootElement.EnumerateArray())
                releases.Add((r.GetProperty("name").GetString() ?? "", r.GetProperty("namespace").GetString() ?? ""));
            var context = dockerContext.Length > 0 ? dockerContext : "default";
            var nfs = (await SharedStorage.Docker(["--context", context, "exec", name + "-control-plane", "kubectl", "--kubeconfig", SharedStorage.AdminConfig,
                "get", "storageclass", NfsStorage.ClassName])).ExitCode == 0;
            return (ClusterAddons.All.Where(a => releases.Contains((a.Release, a.Namespace))).ToList(), nfs);
        }
        finally { scratch.Delete(recursive: true); }
    }

    public async Task Delete(string name, Action<string>? onLine = null)
    {
        var scratch = Directory.CreateTempSubdirectory("dockyard-kind-");
        try { Check(await KindCli.Run(kind, dockerContext, KindCli.Delete(name, Path.Combine(scratch.FullName, "config")), onLine)); }
        finally { scratch.Delete(recursive: true); }
        await ExternalDns.Forget(dockerContext.Length > 0 ? dockerContext : "default", name);
        try { await Task.Run(() => host.Remove(name)); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"{name} was deleted, but its entries are still in the kubeconfig: {ex.Message}");
        }
    }

    // Copies images from the engine into every node, so pods can use them without a registry.
    public async Task Load(string name, IReadOnlyList<string> images, Action<string>? onLine = null) =>
        Check(await KindCli.Run(kind, dockerContext, KindCli.Load(name, images), onLine));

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
        var result = await KindCli.Run(kind, dockerContext, KindCli.Kubeconfig(name));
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
