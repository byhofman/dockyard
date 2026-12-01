using Dockyard.Kind;
using Dockyard.Setup;

namespace Dockyard.Cli;

// dockyard cluster: kind clusters as the dashboard makes them, with the kubeconfig following along, their definitions
// kept, and the add-ons, storage and load balancer it offers.
sealed class Clusters(Action<string> log)
{
    static readonly Lazy<string> context = new(() =>
    {
        using var setup = DockyardSetup.ForThisMachine();
        return setup.LinuxContext;
    });

    public static string Context => context.Value;

    static string KindExe => CliLocator.Locate("kind") ?? throw new InvalidOperationException("kind is not installed: dockyard component add kind");

    static KindActions Actions() => new(KindExe, Context, HostKubeconfig.FromEnvironment()) { Declared = DomainIssuers };

    ClusterLifecycle Lifecycle() => new(Actions(), Context, PushWants, ClusterCa) { Stage = log };

    // kind runs only on the Linux engine: the Windows engine has no clusters, and kind's own error for an engine that is
    // not there says little.
    internal static async Task RequireLinuxEngine(string what = "kind runs")
    {
        var (exit, output, _) = await SharedStorage.Docker(["--context", Context, "version", "--format", "{{.Server.Os}}"]);
        if (exit == 0 && output.Trim() == "linux") return;
        throw new InvalidOperationException(OperatingSystem.IsWindows()
            ? $"{what} on the Linux engine, which is not running: dockyard engine start linux"
            : $"{what} on the Linux engine, which is not running: dockyard engine start");
    }

    public static string ValidName(string? name) => name is not null && KindNames.IsValid(name)
        ? name : throw new UsageException("A cluster name is needed: lower case letters, digits, . and -");

    public static ClusterStorage Storage(string? storage) => storage switch
    {
        null or "none" => ClusterStorage.None,
        "host-folder" => ClusterStorage.HostFolder,
        "nfs" => ClusterStorage.Nfs,
        _ => throw new UsageException($"Unknown storage: {storage}. Storage: none, host-folder, nfs"),
    };

    public static IReadOnlyList<int> Ports(string? ports) => ports is null ? ClusterDefinition.DefaultPorts
        : ClusterDefinitions.ParsePorts(ports) ?? throw new UsageException("--ports takes a list of ports, such as 80,443");

    public static IReadOnlyList<ClusterAddon> Addons(string? names)
    {
        var wanted = (names ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var unknown = wanted.Where(w => ClusterAddons.All.All(a => a.Release != w)).ToList();
        if (unknown.Count > 0) throw new UsageException($"Unknown add-on: {string.Join(", ", unknown)}. Add-ons: {string.Join(", ", ClusterAddons.All.Select(a => a.Release))}");
        return ClusterAddons.All.Where(a => wanted.Contains(a.Release)).ToList();
    }

    public async Task<IReadOnlyList<ClusterInfo>> List()
    {
        await RequireLinuxEngine();
        List<ClusterInfo> clusters = [];
        foreach (var name in await Names()) clusters.Add(await Info(name));
        return clusters;
    }

    public async Task<ClusterInfo> Describe(string name)
    {
        await RequireCluster(name);
        return await Info(name);
    }

    static async Task<ClusterInfo> Info(string name)
    {
        var nodes = await Docker($"read the nodes of {name}", ["--context", Context, "ps", "-a", "--filter", $"label={KindLabels.Cluster}={name}", "--format", "{{.State}}\t{{.Image}}\t{{.Names}}\t{{.Label \"io.x-k8s.kind.role\"}}"]);
        var definition = ClusterDefinitions.Load(name);
        return new(ClusterLine.From(name, definition?.KubernetesVersion, definition is null ? null : Summary(definition), nodes), definition, ClusterNode.Parse(nodes), KindKubeconfig.Key(name));
    }

    async Task<IReadOnlyList<string>> Names()
    {
        var r = await KindCli.Run(KindExe, Context, KindCli.Clusters);
        if (r.ExitCode != 0) throw new InvalidOperationException(r.Error.Trim());
        return r.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(n => !n.StartsWith("No kind clusters", StringComparison.Ordinal)).ToList();
    }

    async Task RequireCluster(string name)
    {
        await RequireLinuxEngine();
        var names = await Names();
        if (!names.Contains(name)) throw new UsageException(Missing(name, names));
    }

    internal static string Missing(string name, IReadOnlyList<string> names) => names.Count == 0
        ? $"There is no cluster {name}, nor any other: dockyard cluster create {name} makes it"
        : $"There is no cluster {name}. Clusters: {string.Join(", ", names)}";

    public async Task Create(string name, int workers, IReadOnlyList<ClusterAddon> addons, ClusterStorage storage, bool loadBalancer, IReadOnlyList<int> ports, string? definition, string? kubernetes = null)
    {
        await RequireLinuxEngine();
        if (workers is < 0 or > 10) throw new UsageException("--workers takes 0 to 10");
        definition ??= KindCli.Config(workers, storage == ClusterStorage.HostFolder);
        if (ClusterDefinitions.Problem(definition) is { } problem) throw new InvalidOperationException(problem);
        var helm = addons.Count > 0 || storage == ClusterStorage.Nfs
            ? CliLocator.Locate("helm") ?? throw new InvalidOperationException("The add-ons and NFS storage go in with Helm, which is not installed: dockyard component add helm")
            : null;
        var image = KindImages.Choose(kubernetes);
        var file = await Lifecycle().Create(name, new ClusterDefinition(definition, storage, addons.Select(a => a.Release).ToList(), loadBalancer, ports, image.Version), helm, log);
        log($"kubectl now uses {KindKubeconfig.Key(name)}, from {file}");
    }

    // The engine's agent keeps the cloud provider, the forwarder and dockyard-nfs running from the definitions.
    static async Task PushWants()
    {
        using var setup = DockyardSetup.ForThisMachine();
        await setup.PushClusterWants();
    }

    static async Task<string> ClusterCa(string cluster)
    {
        using var setup = DockyardSetup.ForThisMachine();
        return await setup.ClusterCa(cluster);
    }

    static async Task<IReadOnlyList<DomainIssuer>> DomainIssuers(string cluster)
    {
        using var setup = DockyardSetup.ForThisMachine();
        return await setup.DomainIssuers(cluster);
    }

    public async Task Recreate(string name, string? definition)
    {
        await RequireLinuxEngine();
        // A cluster that was deleted to be made again, which then failed, has its definition kept aside.
        var saved = ClusterDefinitions.Load(name) ?? ClusterDefinitions.Load(name, ClusterLifecycle.LostFolder)
            ?? throw new InvalidOperationException($"Dockyard has no definition of {name}: the dashboard puts one together from its nodes, under Definition");
        definition ??= saved.Yaml;
        if (ClusterDefinitions.Problem(definition) is { } problem) throw new InvalidOperationException(problem);
        await Remake(name, saved with { Yaml = definition });
        log($"{name} is made again from its definition");
    }

    // kind has no upgrade in place: what runs in the cluster is saved, the cluster is made again on the newer image and it
    // goes back in. An upgrade that did not finish goes on from what was saved.
    public async Task<bool> Upgrade(string name, string? kubernetes)
    {
        await RequireLinuxEngine();
        var saved = ClusterDefinitions.Load(name) ?? throw new InvalidOperationException($"Dockyard has no definition of {name}: the dashboard puts one together from its nodes, under Definition");
        var running = await SharedStorage.Docker(["--context", Context, "inspect", "-f", "{{.Config.Image}}", name + "-control-plane"]);
        if (running.ExitCode != 0 && !NoSuchObject(running.Error))
            throw new InvalidOperationException($"Could not read the Kubernetes version {name} runs: {running.Error.Trim()}");
        var current = running.ExitCode == 0 ? KindImages.VersionOf(running.Output.Trim()) : null;
        var backup = new ClusterBackup(Context, name, log);
        var pending = ClusterBackup.Pending(name);
        string target;
        if (pending is null)
        {
            if (current is null) throw new UsageException($"There is no cluster {name} to upgrade: dockyard cluster recreate {name} makes it again from its definition");
            target = KindImages.UpgradeTarget(current, kubernetes).Version;
        }
        else
        {
            target = pending.To;
            if (kubernetes is not null && KindImages.Choose(kubernetes).Version != target)
                throw new UsageException($"An upgrade of {name} to {target} did not finish: upgrade it to {target} first. What was saved is in {pending.Folder}");
            log($"An upgrade of {name} to {target} did not finish; it goes on from what was saved in {pending.Folder}");
        }
        if (current != target) await Remake(name, saved with { KubernetesVersion = target }, pending is null ? () => backup.Save(current!, target) : null);
        var result = await backup.Restore();
        foreach (var line in result.Lines(name)) log(line);
        log($"{name} runs Kubernetes {target}");
        return result.NotApplied.Count == 0;
    }

    Task Remake(string name, ClusterDefinition wanted, Func<Task>? save = null) =>
        Lifecycle().Remake(name, wanted, wanted.Addons.Count > 0 || wanted.Storage == ClusterStorage.Nfs ? CliLocator.Locate("helm") : null, log, save);

    // A running cluster's add-ons and NFS storage, as the dashboard's Add-ons does; the rest is its nodes' and needs recreate.
    public async Task Edit(string name, string? addons, string? storage)
    {
        await RequireCluster(name);
        var saved = ClusterDefinitions.Load(name) ?? throw new InvalidOperationException($"Dockyard has no definition of {name}: the dashboard puts one together from its nodes, under Definition");
        var helm = CliLocator.Locate("helm") ?? throw new InvalidOperationException("The add-ons go in with Helm, which is not installed: dockyard component add helm");
        var wanted = addons is null ? saved.AddonList : Addons(addons);
        var wantedStorage = storage is null ? saved.Storage : Storage(storage);
        if (wantedStorage != saved.Storage && (wantedStorage == ClusterStorage.HostFolder || saved.Storage == ClusterStorage.HostFolder))
            throw new InvalidOperationException("The shared host folder is mounted on each node when kind makes it: change it with dockyard cluster recreate and --file");
        bool? nfs = wantedStorage == saved.Storage ? null : wantedStorage == ClusterStorage.Nfs;
        await Actions().EditAddons(name, saved.AddonList, wanted, helm, ClusterCa, log, nfs);
        ClusterDefinitions.Save(name, saved with { Addons = wanted.Select(a => a.Release).ToList(), Storage = wantedStorage });
        await PushWants();
        log($"{name} is changed");
    }

    public async Task DashboardToken(string name)
    {
        await RequireCluster(name);
        log(await Headlamp.Token(Context, name));
    }

    public async Task Delete(string name)
    {
        await RequireLinuxEngine();
        await Lifecycle().Delete(name, log);
        log($"Deleted {name}");
    }

    public async Task Load(string name, IReadOnlyList<string> images)
    {
        await RequireCluster(name);
        await Actions().Load(name, images, log);
        log($"Loaded {string.Join(", ", images)} into {name}");
        if (KindActions.PullPolicyNote(images) is { } note) log(note);
    }

    public async Task<IReadOnlyList<ClusterVolume>> Volumes(string name)
    {
        await RequireCluster(name);
        if ((await Docker($"check whether {name} runs", ["--context", Context, "inspect", "-f", "{{.State.Running}}", name + "-control-plane"])).Trim() != "true")
            throw new InvalidOperationException($"{name} is stopped: its storage is read from the cluster, so start it first");
        return await ClusterVolumes.Read(Context, name);
    }

    public static string? HostFolder(ClusterVolume volume) =>
        ClusterVolumes.HostFolder(volume, wslEngine: OperatingSystem.IsWindows(), linuxHost: OperatingSystem.IsLinux());

    public async Task Use(string name)
    {
        await RequireCluster(name);
        log($"kubectl now uses {KindKubeconfig.Key(name)}, from {await Actions().UseContext(name)}");
    }

    public async Task Kubeconfig(string name)
    {
        await RequireCluster(name);
        log((await Actions().Kubeconfig(name)).TrimEnd());
    }

    public void Definition(string name) =>
        log((ClusterDefinitions.Load(name) ?? throw new InvalidOperationException($"Dockyard has no definition of {name}")).Yaml.TrimEnd());

    static string Summary(ClusterDefinition d) =>
        string.Join(", ", new[]
        {
            d.Storage switch { ClusterStorage.HostFolder => "shared host folder", ClusterStorage.Nfs => "NFS storage", _ => null },
            d.LoadBalancer ? $"ports {string.Join(',', d.LoadBalancerPorts)}" : null,
        }.Concat(d.AddonList.Select(a => a.Title)).OfType<string>()) is { Length: > 0 } extras ? extras : "-";

    // docker inspect of a container that is not there.
    internal static bool NoSuchObject(string error) => error.Contains("no such object", StringComparison.OrdinalIgnoreCase);

    // An empty answer from a failed docker command is no answer: it fails with docker's error.
    internal static async Task<string> Docker(string what, IReadOnlyList<string> args)
    {
        var (exit, output, error) = await SharedStorage.Docker(args);
        return exit == 0 ? output : throw new InvalidOperationException($"Could not {what}: {(error.Trim() is { Length: > 0 } e ? e : $"docker exited with {exit}")}");
    }
}

// One row of dockyard cluster ls. The node containers say whether it runs and, for a cluster made elsewhere, its version.
sealed record ClusterLine(string Name, string Kubernetes, string Nodes, string Details)
{
    public static ClusterLine From(string name, string? kubernetes, string? details, string nodeStates)
    {
        var nodes = nodeStates.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split('\t')).ToList();
        var running = nodes.Count(n => n[0] == "running");
        var version = kubernetes ?? nodes.Select(n => n.Length > 1 ? KindImages.VersionOf(n[1]) : null).FirstOrDefault(v => v is not null);
        var state = nodes.Count == 0 ? "no nodes" : running == nodes.Count ? $"{running} running" : $"{running} of {nodes.Count} running";
        return new(name, version ?? "-", state, details ?? "made elsewhere");
    }
}

sealed record ClusterNode(string Name, string Role, string State, string Image)
{
    // docker ps lines of State, Image, Names and the kind role label, tab separated.
    public static IReadOnlyList<ClusterNode> Parse(string lines) => lines.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(l => l.Split('\t'))
        .Select(p => new ClusterNode(p.ElementAtOrDefault(2) ?? "", p.ElementAtOrDefault(3) is { Length: > 0 } role ? role : "-", p[0], p.ElementAtOrDefault(1) ?? ""))
        .OrderBy(n => n.Role != "control-plane").ThenBy(n => n.Name).ToList();
}

sealed record ClusterInfo(ClusterLine Line, ClusterDefinition? Definition, IReadOnlyList<ClusterNode> Nodes, string Context);
