using System.Reflection;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Clusters;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Tests;

// The create and add-ons dialogs build their add-on boxes from Dockyard.Kind's list, and keep what one needs with it.
public sealed class ClusterDialogTests
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    static ContainerSummary Node(string cluster) => new()
    {
        Id = $"{cluster}-id", Names = [$"/{cluster}-control-plane"], State = "running", Image = "kindest/node:v1.37.0",
        Labels = new() { [KindClusters.ClusterLabel] = cluster, [KindClusters.RoleLabel] = "control-plane" },
    };

    static async Task<ShellViewModel> Shell(string? helm)
    {
        var shell = new ShellViewModel(new RecordingSetup(), new ToolCheck(_ => Task.FromResult(true)));
        var client = new DockerClient(Dockyard.Engine.Transport.DockerEndpoint.Parse("unix:///nonexistent.sock"));
        typeof(EngineSession).GetField("client", Any)!.SetValue(shell.Session, client);
        typeof(EngineSession).GetProperty(nameof(EngineSession.State))!.SetValue(shell.Session, SessionState.Unavailable);
        shell.Session.Containers.Reset([Node("dev")]);
        await shell.Clusters.Reload();
        typeof(ClustersViewModel).GetField("kind", Any)!.SetValue(shell.Clusters, "kind");
        shell.Clusters.LocateHelm = () => helm;
        return shell;
    }

    static List<DialogField> Boxes(Dialog dialog) => dialog.Fields.Where(f => f.IsCheck).ToList();

    static DialogField Box(Dialog dialog, ClusterAddon addon, string cluster) => dialog.Fields.Single(f => f.Label == addon.Choice(cluster));

    [Fact]
    public Task Create_offers_every_addon_in_Kind_s_words_with_metrics_server_ticked() => HeadlessUi.Run(async () =>
    {
        var shell = await Shell("helm");
        shell.Clusters.CreateCommand.Execute(null);
        var dialog = shell.Notices.Dialog!;

        Assert.Equal(ClusterAddons.All.Select(a => a.Choice("<name>")), Boxes(dialog).Skip(1).Select(f => f.Label));
        Assert.Equal([true, false, false, false, false], Boxes(dialog).Skip(1).Select(f => f.IsChecked));
    });

    [Fact]
    public Task Without_Helm_create_offers_no_addons() => HeadlessUi.Run(async () =>
    {
        var shell = await Shell(null);
        shell.Clusters.CreateCommand.Execute(null);

        Assert.DoesNotContain(shell.Notices.Dialog!.Fields, f => ClusterAddons.All.Any(a => a.Choice("<name>") == f.Label));
    });

    [Fact]
    public Task Headlamp_brings_Traefik_and_goes_with_it_in_both_dialogs() => HeadlessUi.Run(async () =>
    {
        var shell = await Shell("helm");
        shell.Clusters.CreateCommand.Execute(null);
        var create = shell.Notices.Dialog!;
        shell.Clusters.OpenAddons(shell.Clusters.Rows.Single(), new ClusterDefinition("", ClusterStorage.None, []), "helm");
        var edit = shell.Notices.Dialog!;

        foreach (var (dialog, cluster) in new[] { (create, "<name>"), (edit, "dev") })
        {
            var headlamp = Box(dialog, Headlamp.Addon, cluster);
            var traefik = Box(dialog, ClusterAddons.Traefik, cluster);

            headlamp.IsChecked = true;
            Assert.True(traefik.IsChecked);
            traefik.IsChecked = false;
            Assert.False(headlamp.IsChecked);
            traefik.IsChecked = true;
            Assert.False(headlamp.IsChecked);
        }
    });

    [Fact]
    public Task The_addons_dialog_speaks_of_the_cluster_and_adds_what_an_addon_it_has_needs() => HeadlessUi.Run(async () =>
    {
        var shell = await Shell("helm");
        shell.Clusters.OpenAddons(shell.Clusters.Rows.Single(), new ClusterDefinition("", ClusterStorage.Nfs, ["metrics-server", "headlamp"]), "helm");
        var dialog = shell.Notices.Dialog!;

        Assert.Equal(ClusterAddons.All.Select(a => a.Choice("dev")), Boxes(dialog).Select(f => f.Label));
        Assert.Equal([true, true, false, false, true], Boxes(dialog).Select(f => f.IsChecked));
        Assert.Equal(AddonChoices.StorageChoices[2], dialog.Fields.Single(f => f.Label == "Storage that every node can use at once").Value);
    });

    [Fact]
    public Task A_duplicate_starts_from_the_other_cluster_s_addons_and_storage() => HeadlessUi.Run(async () =>
    {
        var shell = await Shell("helm");
        shell.Clusters.Selected = shell.Clusters.Rows.Single();
        typeof(ClustersViewModel).GetMethod("AskCreate", Any)!.Invoke(shell.Clusters,
            [new ClusterDefinition(KindCli.Config(0, true), ClusterStorage.HostFolder, ["traefik", "cert-manager"]), "dev", false]);
        var dialog = shell.Notices.Dialog!;

        Assert.Equal("Duplicate dev", dialog.Title);
        Assert.Equal([false, true, true, false, false], Boxes(dialog).Skip(1).Select(f => f.IsChecked));
        Assert.Equal(AddonChoices.StorageChoices[1], dialog.Fields.Single(f => f.Label == "Storage that every node can use at once").Value);
    });

    [Theory]
    [InlineData("Node-local only (standard)", 0)]
    [InlineData("Shared host folder (class \"shared\", ReadWriteMany)", 1)]
    [InlineData("NFS (class \"nfs\", served by the dockyard-nfs container)", 2)]
    public void A_storage_choice_reads_back_as_its_storage(string choice, int storage) =>
        Assert.Equal((ClusterStorage)storage, AddonChoices.StorageOf(choice));

    [Fact]
    public void NFS_is_offered_only_with_Helm()
    {
        Assert.Equal(3, AddonChoices.StorageField(ClusterStorage.Nfs, hasHelm: true).Choices!.Count);
        var without = AddonChoices.StorageField(ClusterStorage.Nfs, hasHelm: false);
        Assert.Equal(2, without.Choices!.Count);
        Assert.Equal(AddonChoices.StorageChoices[0], without.Value);
    }
}
