using Dockyard.Dashboard.Store;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Containers")]
public sealed class SystemContainerTests
{
    static ContainerItem Item(string name, string state = "running", params (string Key, string Value)[] labels)
    {
        var item = new ContainerItem(name);
        item.Update(new ContainerSummary { Id = name, Names = ["/" + name], State = state, Labels = labels.ToDictionary(l => l.Key, l => l.Value) });
        return item;
    }

    [Fact]
    public void Dockyards_own_containers_are_one_group_at_the_end_and_not_managed_here()
    {
        var web = Item("web");
        var nfs = Item("dockyard-nfs", "exited", (ContainerLabels.Service, "nfs"));
        var provider = Item("dockyard-cloud-provider-kind", "running", (ContainerLabels.Service, "cloud-provider-kind"));
        var zeta = Item("zeta");

        var rows = ContainerStore.BuildRows([nfs, zeta, provider, web], "");

        Assert.Equal<object>([web, zeta, new SystemRow(1, 2, true), provider, nfs], rows);
        Assert.True(nfs.IsSystem && nfs.IsGrouped && !nfs.IsManaged);
        Assert.True(web.IsManaged);
    }

    [Fact]
    public void The_group_can_be_collapsed_or_hidden_and_follows_the_filter()
    {
        var web = Item("web");
        var nfs = Item("dockyard-nfs", "running", (ContainerLabels.Service, "nfs"));

        Assert.Equal<object>([web, new SystemRow(1, 1, false)], ContainerStore.BuildRows([web, nfs], "", collapsed: new HashSet<string> { SystemRow.Key }));
        Assert.Equal<object>([web], ContainerStore.BuildRows([web, nfs], "", showSystem: false));
        Assert.Equal<object>([new SystemRow(1, 1, true), nfs], ContainerStore.BuildRows([web, nfs], "nfs"));
    }

    [Fact]
    public void A_helper_is_never_listed_and_a_service_is_shown_as_dockyards_own()
    {
        var store = new ContainerStore();
        ContainerSummary Summary(string name, string label) =>
            new() { Id = name, Names = ["/" + name], State = "running", Labels = new() { [label] = "1" } };

        store.Reset([Summary("holder", ContainerLabels.Helper), Summary("dockyard-dns", ContainerLabels.Service)]);
        store.Upsert(Summary("scan", ContainerLabels.Helper));

        var shown = Assert.Single(store.Items);
        Assert.Equal("dockyard-dns", shown.Name);
        Assert.True(shown.IsSystem);
    }

    [Fact]
    public void Dockyards_labels_stay_as_they_are_on_the_wire()
    {
        Assert.Equal(("dockyard.helper", "dockyard.service", "io.x-k8s.kind.cluster"), (ContainerLabels.Helper, ContainerLabels.Service, ContainerLabels.KindCluster));
        Assert.True(ContainerLabels.IsHidden(new Dictionary<string, string> { ["dockyard.helper"] = "1" }));
        Assert.False(ContainerLabels.IsHidden(new Dictionary<string, string> { ["dockyard.service"] = "dns" }));
    }
}
