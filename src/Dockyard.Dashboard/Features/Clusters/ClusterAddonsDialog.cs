using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Features.Clusters;

// The add-ons and storage dialog over a running cluster as it is now. A change to or from the shared host folder makes
// its button Recreate.
sealed class ClusterAddonsDialog
{
    readonly KindCluster cluster;
    readonly ClusterDefinition current;
    readonly AddonChoices addons;
    readonly DialogField storage;

    public ClusterAddonsDialog(KindCluster cluster, ClusterDefinition current)
    {
        this.cluster = cluster;
        this.current = current;
        addons = new AddonChoices(cluster.Name, a => current.Addons.Contains(a.Release));
        storage = AddonChoices.StorageField(current.Storage, hasHelm: true);
    }

    public IReadOnlyList<ClusterAddon> Chosen => addons.Chosen;
    public ClusterStorage Storage => AddonChoices.StorageOf(storage.Value);
    public bool NeedsRecreate => ClusterLifecycle.NeedsRemake(current, Storage);

    // apply: changes the cluster to what is chosen.
    public Dialog Build(Func<Dialog, Task> apply)
    {
        var dialog = new Dialog($"{cluster.Name}: add-ons and storage",
            "Add-ons and NFS change on the running cluster. A change to or from the shared host folder makes it Recreate: the cluster is deleted, with everything in it, and made again with these choices. Workers and the kind config change under Definition.", "Apply",
            apply, fields: [.. addons.Fields, storage], canConfirm: _ => ClusterAddons.Problem(addons.Chosen) is null);
        storage.Changed += () =>
        {
            dialog.ConfirmText = NeedsRecreate ? "Recreate" : "Apply";
            dialog.IsDanger = NeedsRecreate;
        };
        return dialog;
    }
}
