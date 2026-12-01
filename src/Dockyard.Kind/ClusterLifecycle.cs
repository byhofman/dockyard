namespace Dockyard.Kind;

// Creating, making again and deleting a cluster with what follows it along: its definition, the agent's wants, its load
// balancer's proxies, and a definition kept aside when making it again failed. The CLI and the dashboard both go through
// this, so a failure leaves the same state whichever made the cluster.
sealed class ClusterLifecycle(KindActions actions, string dockerContext, Func<Task> pushWants, Func<string, Task<string>> clusterCa)
{
    readonly string context = Dockyard.Engine.DockerContext.ForCli(dockerContext);

    // Where the agent does not look, so nothing runs for a cluster that is not there.
    public static string LostFolder => Path.Combine(ClusterDefinitions.Folder, "lost");

    public Action<string> Stage { get; init; } = _ => { };

    // Returns the kubeconfig file the cluster's context went into.
    public async Task<string> Create(string name, ClusterDefinition definition, string? helm, Action<string>? onLine)
    {
        ClusterDefinitions.Save(name, definition);
        await pushWants();
        string file;
        try
        {
            file = await actions.Create(name, onLine, storage: definition.Storage, addons: definition.AddonList, helm: helm, definition: definition.Yaml,
                publishNames: definition.LoadBalancer, clusterCa: clusterCa, image: KindImages.For(definition.KubernetesVersion));
        }
        catch
        {
            if (await HasNodes(name)) throw;
            ClusterDefinitions.Remove(name);
            await pushWants();
            throw;
        }
        ClusterDefinitions.Remove(name, LostFolder);
        return file;
    }

    // kind changes nothing in a cluster that exists: recreate, a change to or from the host folder and upgrade all delete
    // it, with everything in it, and make it again from the definition. Without Helm the add-ons are left out.
    public async Task Remake(string name, ClusterDefinition wanted, string? helm, Action<string>? onLine, Func<Task>? save = null)
    {
        var remade = wanted with { Addons = helm is null ? [] : wanted.Addons };
        // A node image that cannot be had, offline or with the registry down, must fail before anything is deleted.
        var image = KindImages.For(remade.KubernetesVersion);
        if (image is not null) await EnsureImage(image.Reference);
        if (save is not null) await save();
        Stage($"Deleting {name}");
        await actions.Delete(name, onLine);
        await RemoveProxies(name);
        ClusterDefinitions.Save(name, remade);
        await pushWants();
        try
        {
            await actions.Create(name, onLine, storage: remade.Storage, addons: remade.AddonList, helm: helm, definition: remade.Yaml,
                publishNames: remade.LoadBalancer, clusterCa: clusterCa, image: image);
        }
        catch (Exception ex)
        {
            if (await HasNodes(name)) throw;
            ClusterDefinitions.Remove(name);
            ClusterDefinitions.Save(name, remade, LostFolder);
            await pushWants();
            throw new InvalidOperationException($"{name} was deleted, and making it again failed: {ex.Message} Its definition is kept, to make it again once the cause is fixed.", ex);
        }
        ClusterDefinitions.Remove(name, LostFolder);
    }

    public async Task Delete(string name, Action<string>? onLine)
    {
        await actions.Delete(name, onLine);
        try { await RemoveProxies(name); }
        finally
        {
            ClusterDefinitions.Remove(name);
            await pushWants();
        }
    }

    async Task<bool> HasNodes(string name)
    {
        var (exit, output, _) = await DockerCommand.Run(["--context", context, "ps", "-aq", "--filter", $"label={KindLabels.Cluster}={name}"]);
        return exit == 0 && output.Trim().Length > 0;
    }

    // The cloud provider stops looking after a cluster that is gone, so its proxies would stay behind, and the forwarder too.
    async Task RemoveProxies(string name)
    {
        List<string> proxies = [];
        foreach (var label in new[] { KindLabels.LoadBalancerCluster, KindLabels.ForwarderCluster })
        {
            var (exit, output, error) = await DockerCommand.Run(["--context", context, "ps", "-aq", "--filter", $"label={label}={name}"]);
            if (exit != 0) throw new InvalidOperationException($"Could not find the load balancer and forwarder of {name}: {error.Trim()}");
            proxies.AddRange(output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        if (proxies.Count == 0) return;
        var removed = await DockerCommand.Run(["--context", context, "rm", "-f", .. proxies]);
        if (removed.ExitCode != 0) throw new InvalidOperationException($"Could not remove the load balancer and forwarder of {name}: {removed.Error.Trim()}");
    }

    async Task EnsureImage(string reference)
    {
        if ((await DockerCommand.Run(["--context", context, "image", "inspect", "--format", "{{.Id}}", reference])).ExitCode == 0) return;
        Stage($"Pulling {reference.Split('@')[0]}");
        var (exit, _, error) = await DockerCommand.Run(["--context", context, "pull", reference]);
        if (exit != 0) throw new InvalidOperationException($"Could not pull {reference.Split('@')[0]}: {error.Trim()}");
    }
}
