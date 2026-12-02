using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Clusters;

namespace Dockyard.Dashboard.Tests;

// The create and add-ons dialogs on their own, without the clusters screen that opens them.
[Trait("Kind", "Unit")]
[Trait("Component", "Clusters")]
public sealed class ClusterDialogModelTests
{
    static readonly KindCluster Dev = new("dev", [new KindNode("dev-control-plane", "control-plane", "running")], "v1.33.1", 6443);

    static DialogField Field(IEnumerable<DialogField> fields, string label) => fields.Single(f => f.Label == label);

    [Fact]
    public void The_create_dialog_writes_kind_s_config_until_it_is_changed_by_hand()
    {
        var create = new ClusterCreateDialog("helm", () => [Dev]);
        var definition = Field(create.Fields, "Definition: kind's cluster config, from the choices above until you change it");

        Field(create.Fields, "Worker nodes").Choice = "2";
        Assert.Equal(KindCli.Config(2), definition.Text);

        definition.Text = KindCli.Config(1);
        Field(create.Fields, "Worker nodes").Choice = "3";
        Assert.Equal(KindCli.Config(1), definition.Text);
        Assert.Equal(KindCli.Config(1), create.Definition.Yaml);
    }

    [Fact]
    public void The_create_dialog_refuses_a_name_a_cluster_has()
    {
        var create = new ClusterCreateDialog("helm", () => [Dev]);
        var name = Field(create.Fields, "Name");

        name.Text = "dev";
        Assert.False(create.CanCreate);
        name.Text = "test";
        Assert.True(create.CanCreate);

        string? made = null;
        var dialog = create.Build((_, n, d) => { made = $"{n} {string.Join(",", d.Addons)}"; return Task.CompletedTask; });
        Assert.Equal("Create a kind cluster", dialog.Title);
        dialog.ConfirmCommand.Execute(null);
        Assert.Equal("test metrics-server", made);
    }

    [Fact]
    public void A_lost_cluster_is_made_again_under_its_own_name()
    {
        var create = new ClusterCreateDialog("helm", () => [], new ClusterDefinition(KindCli.Config(0), ClusterStorage.None, ["traefik"]), "dev", lost: true);

        Assert.Equal("Make dev again", create.Title);
        Assert.Equal("dev", create.Name);
        Assert.Equal(["traefik"], create.Definition.Addons);
    }

    [Fact]
    public void The_addons_dialog_turns_into_recreate_for_the_host_folder_and_back()
    {
        var addons = new ClusterAddonsDialog(Dev, new ClusterDefinition("", ClusterStorage.None, ["metrics-server"]));
        var dialog = addons.Build(_ => Task.CompletedTask);
        var storage = Field(dialog.Fields, "Storage that every node can use at once");

        Assert.Equal("Apply", dialog.ConfirmText);
        storage.Choice = AddonChoices.StorageChoices[1];
        Assert.Equal(ClusterStorage.HostFolder, addons.Storage);
        Assert.Equal("Recreate", dialog.ConfirmText);
        Assert.True(dialog.IsDanger);
        storage.Choice = AddonChoices.StorageChoices[2];
        Assert.Equal("Apply", dialog.ConfirmText);
        Assert.False(dialog.IsDanger);
        Assert.Equal(["metrics-server"], addons.Chosen.Select(a => a.Release));
    }
}
