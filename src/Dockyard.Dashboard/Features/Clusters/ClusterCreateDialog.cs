using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Store;

namespace Dockyard.Dashboard.Features.Clusters;

// The dialog that creates a cluster, duplicates one or makes a lost one again. What to put in comes first, kind's config
// that follows from it last: the form writes it until it is changed by hand. A duplicate starts from the other cluster's.
sealed class ClusterCreateDialog
{
    public static readonly IReadOnlyList<string> WorkerChoices = ["None", "1", "2", "3"];

    readonly string? helm;
    readonly Func<IEnumerable<KindCluster>> clusters;
    readonly DialogField name, workers, version, storage, balancer, ports, definition;
    readonly AddonChoices addons;
    string? generated;

    // from and fromName: the definition and cluster a duplicate or a lost cluster starts from. helm: where Helm is, null
    // without it, which leaves out the add-ons. clusters: the clusters there are now, whose names and ports are taken.
    public ClusterCreateDialog(string? helm, Func<IEnumerable<KindCluster>> clusters, ClusterDefinition? from = null, string? fromName = null, bool lost = false)
    {
        this.helm = helm;
        this.clusters = clusters;
        name = new DialogField("Name", lost ? fromName! : "", placeholder: "dev");
        workers = new DialogField("Worker nodes", choices: WorkerChoices);
        version = new DialogField("Kubernetes version", choices: KindImages.All.Select(i => i.Version).ToList())
        {
            Choice = KindImages.For(from?.KubernetesVersion)?.Version ?? KindImages.Default.Version,
        };
        storage = AddonChoices.StorageField(from?.Storage ?? ClusterStorage.None, helm is not null);
        balancer = DialogField.Check("Reach its apps from this computer, by name: a load balancer gives LoadBalancer services an address, ingress hosts answer as <host>.<name>.dockyard.internal, and external-dns publishes them", from?.LoadBalancer ?? true);
        ports = ClusterPorts.Field(from?.Ports ?? ClusterDefinition.DefaultPorts, null, clusters);
        ports.IsShown = balancer.IsChecked;
        balancer.Changed += () => ports.IsShown = balancer.IsChecked;
        addons = new AddonChoices("<name>", a => from?.Addons.Contains(a.Release) ?? a == ClusterAddons.MetricsServer);
        generated = from is null ? KindCli.Config(0) : null;
        definition = DialogField.Code("Definition: kind's cluster config, from the choices above until you change it", from?.Yaml ?? generated!, Shared.CodeLanguage.Yaml, ClusterDefinitions.Problem);
        Title = lost ? $"Make {fromName} again" : fromName is null ? "Create a kind cluster" : $"Duplicate {fromName}";
        Message = (lost ? "From the definition kept when making it again failed. " : fromName is null ? "What is ticked is a good start. Each node is a container on the Linux engine. The first cluster pulls kind's node image, which takes a few minutes. " : $"From {fromName}'s definition. ")
            + "Its context goes into your kubeconfig and becomes the current one."
            + (helm is null ? " Add Helm in Dockyard's window for metrics-server, Traefik and NFS storage." : "");
        Fields =
        [
            name, version, .. from is null ? [workers] : Array.Empty<DialogField>(), storage, balancer, ports,
            .. helm is null ? Array.Empty<DialogField>() : addons.Fields, definition,
        ];
        workers.Changed += Regenerate;
        storage.Changed += Regenerate;
    }

    public string Title { get; }
    public string Message { get; }
    public IReadOnlyList<DialogField> Fields { get; }
    public string Name => name.Value;

    public ClusterDefinition Definition => new(definition.Text, AddonChoices.StorageOf(storage.Value), Chosen.Select(a => a.Release).ToList(),
        LoadBalancer: balancer.IsChecked, Ports: ClusterDefinitions.ParsePorts(ports.Text) ?? ClusterDefinition.DefaultPorts, KubernetesVersion: version.Value);

    public bool CanCreate => KindClusters.IsValidName(name.Value) && clusters().All(c => c.Name != name.Value) && definition.Problem is null
        && (!balancer.IsChecked || ports.Problem is null) && ClusterAddons.Problem(Chosen) is null;

    IReadOnlyList<ClusterAddon> Chosen => helm is null ? [] : addons.Chosen;

    public static int Workers(string choice) => int.TryParse(choice, out var n) ? n : 0;

    // create: makes the cluster this dialog's name and definition describe.
    public Dialog Build(Func<Dialog, string, ClusterDefinition, Task> create) =>
        new(Title, Message, "Create", d => create(d, Name, Definition), fields: Fields, canConfirm: _ => CanCreate);

    void Regenerate()
    {
        if (generated is null || definition.Text != generated) return;
        generated = KindCli.Config(Workers(workers.Value), AddonChoices.StorageOf(storage.Value) == ClusterStorage.HostFolder);
        definition.Text = generated;
    }
}
