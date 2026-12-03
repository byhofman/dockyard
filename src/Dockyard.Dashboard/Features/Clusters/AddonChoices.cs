using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Features.Clusters;

// The add-on boxes of the create and add-ons dialogs, one per add-on Dockyard.Kind has, in its order and with its words.
// What one needs is ticked with it, and goes when what it needs is unticked, so the dialog never offers a list Kind refuses.
sealed class AddonChoices
{
    readonly List<(ClusterAddon Addon, DialogField Field)> boxes;

    // cluster: the name the choices speak of, such as <name> while it is still being typed.
    public AddonChoices(string cluster, Func<ClusterAddon, bool> isChecked)
    {
        boxes = ClusterAddons.All.Select(a => (a, DialogField.Check(a.Choice(cluster), isChecked(a)))).ToList();
        foreach (var (addon, field) in boxes)
            field.Changed += () =>
            {
                if (field.IsChecked)
                    foreach (var needed in addon.Requires) Box(needed).IsChecked = true;
                else
                    foreach (var dependent in ClusterAddons.Dependents(addon)) Box(dependent.Release).IsChecked = false;
            };
        // A definition or cluster that has one without what it needs starts with that ticked too.
        foreach (var (addon, field) in boxes.Where(b => b.Field.IsChecked).ToList())
            foreach (var needed in addon.Requires) Box(needed).IsChecked = true;
    }

    DialogField Box(string release) => boxes.Single(b => b.Addon.Release == release).Field;

    public IReadOnlyList<DialogField> Fields => boxes.Select(b => b.Field).ToList();

    public IReadOnlyList<ClusterAddon> Chosen => boxes.Where(b => b.Field.IsChecked).Select(b => b.Addon).ToList();

    // The storage choices, in ClusterStorage's order: NFS only with Helm, which installs its driver.
    public static readonly IReadOnlyList<string> StorageChoices =
    [
        "Node-local only (standard)",
        "Shared host folder (class \"shared\", ReadWriteMany)",
        "NFS (class \"nfs\", served by the dockyard-nfs container)",
    ];

    public static DialogField StorageField(ClusterStorage current, bool hasHelm)
    {
        var choices = hasHelm ? StorageChoices : StorageChoices.Take(2).ToList();
        return new DialogField("Storage that every node can use at once", choices: choices)
        {
            Choice = choices[current switch { ClusterStorage.HostFolder => 1, ClusterStorage.Nfs when hasHelm => 2, _ => 0 }],
        };
    }

    public static ClusterStorage StorageOf(string choice) => StorageChoices.ToList().IndexOf(choice) switch
    {
        1 => ClusterStorage.HostFolder,
        2 => ClusterStorage.Nfs,
        _ => ClusterStorage.None,
    };
}
