namespace Dockyard.Kind;

// Creating, changing, upgrading, making again and deleting a cluster with what follows it along: its definition, the
// agent's wants, its load balancer's proxies, what an upgrade saved, and a definition kept aside when making it again
// failed. The CLI and the dashboard both go through this, so a failure leaves the same state whichever made the cluster.
sealed class ClusterLifecycle(KindActions actions, string dockerContext, Func<Task> pushWants, Func<string, Task<string>> clusterCa)
{
    readonly string context = Dockyard.Engine.DockerContext.ForCli(dockerContext);

    // Where the agent does not look, so nothing runs for a cluster that is not there.
    public static string LostFolder => Path.Combine(ClusterDefinitions.Folder, "lost");

    public Action<string> Stage { get; init; } = _ => { };

    // Returns the kubeconfig file the cluster's context went into.
    public async Task<string> Create(string name, ClusterDefinition definition, string? helm, Action<string>? onLine)
    {
        ClusterAddons.Require(definition.AddonList);
        ClusterDefinitions.Save(name, definition);
        await pushWants();
        string file;
        try
        {
            file = await actions.Create(name, definition, helm, clusterCa, onLine);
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
        ClusterAddons.Require(remade.AddonList);
        // A node image that cannot be had, offline or with the registry down, must fail before anything is deleted.
        var image = KindImages.For(remade.KubernetesVersion);
        if (image is null && remade.KubernetesVersion is { } unlisted)
            throw new InvalidOperationException($"{name} is on Kubernetes {unlisted}, which Dockyard has no node image of any more, so it would be made again on another version. Nothing was changed: upgrade it, or make a new cluster.");
        if (image is not null) await EnsureImage(image.Reference);
        if (save is not null) await save();
        Stage($"Deleting {name}");
        await actions.Delete(name, onLine);
        await RemoveProxies(name);
        ClusterDefinitions.Save(name, remade);
        await pushWants();
        try
        {
            await actions.Create(name, remade, helm, clusterCa, onLine);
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

    // The definition as the cluster is now, kept when it differs: a chart taken out with helm or kubectl, or NFS removed
    // by hand, is gone from it too. The host folder is the nodes' own and stays as it was made.
    public async Task<ClusterDefinition> Current(string name, ClusterDefinition saved, string helm)
    {
        var (actual, nfs) = await actions.Actual(name, helm);
        var current = saved with
        {
            Addons = actual.Select(a => a.Release).ToList(),
            Storage = saved.Storage == ClusterStorage.HostFolder ? ClusterStorage.HostFolder : nfs ? ClusterStorage.Nfs : ClusterStorage.None,
        };
        if (current.Addons.SequenceEqual(saved.Addons) && current.Storage == saved.Storage) return saved;
        ClusterDefinitions.Save(name, current);
        await pushWants();
        return current;
    }

    // The host folder is mounted on each node when kind makes it: a change to or from it makes the cluster again.
    public static bool NeedsRemake(ClusterDefinition current, ClusterStorage storage) =>
        (storage == ClusterStorage.HostFolder) != (current.Storage == ClusterStorage.HostFolder);

    // A running cluster's add-ons and storage as chosen, its definition and the agent's wants following. Returns whether
    // the cluster was made again, which a change to or from the host folder takes.
    public async Task<bool> Change(string name, ClusterDefinition current, IReadOnlyList<ClusterAddon> addons, ClusterStorage storage, string helm, Action<string>? onLine)
    {
        var wanted = current with { Addons = addons.Select(a => a.Release).ToList(), Storage = storage };
        if (NeedsRemake(current, storage))
        {
            await Remake(name, wanted with { Yaml = KindCli.WithSharedStorage(current.Yaml, storage == ClusterStorage.HostFolder) }, helm, onLine);
            return true;
        }
        await actions.EditAddons(name, current.AddonList, addons, NfsStorage.Change(current.Storage, storage), helm, clusterCa, onLine);
        ClusterDefinitions.Save(name, wanted);
        await pushWants();
        return false;
    }

    // kind has no upgrade in place: what runs in the cluster is saved, it is made again on the target's node image and
    // what was saved goes back in. An upgrade that did not finish goes on from what it saved; running is the version
    // the cluster runs now, null when it is gone.
    public async Task<RestoreResult> Upgrade(string name, ClusterDefinition saved, string? running, string target, string? helm, Action<string>? onLine)
    {
        var backup = new ClusterBackup(context, name, onLine);
        if (running != target)
        {
            Func<Task>? save = ClusterBackup.Pending(name) is null
                ? async () => { Stage($"Saving what runs in {name}"); await backup.Save(running!, target); }
                : null;
            await Remake(name, saved with { KubernetesVersion = target }, helm, onLine, save);
        }
        return await PutBack(name, onLine);
    }

    // What an upgrade saved goes back in; kept on disk while anything did not apply, so upgrading again tries once more.
    public async Task<RestoreResult> PutBack(string name, Action<string>? onLine)
    {
        Stage($"Putting back what ran in {name}");
        return await new ClusterBackup(context, name, onLine).Restore();
    }

    // Definitions of clusters that were deleted to be made again, which then failed, and are not there now.
    public static IReadOnlyList<string> Lost(IEnumerable<string> existing, string? folder = null) =>
        ClusterDefinitions.Names(folder ?? LostFolder).Except(existing).ToList();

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
