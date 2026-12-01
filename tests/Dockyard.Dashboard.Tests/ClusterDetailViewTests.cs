using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Features.Clusters;
using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Shell;
using Dockyard.Kind;

namespace Dockyard.Dashboard.Tests;

public sealed class ClusterDetailViewTests
{
    [Fact]
    public async Task The_logs_tab_is_the_cluster_s_own_and_picking_it_reaches_the_detail()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ClusterDetailViewTests).Assembly);
        var (tab, context, own) = await session.Dispatch(() =>
        {
            var shell = new ShellViewModel();
            var containers = shell.Containers;
            var cluster = new KindCluster("dev", [new KindNode("dev-control-plane", "control-plane", "running")], "v1.33.1", 6443);
            using var detail = new ClusterDetail(shell.Clusters, cluster, containers, () => { });
            var window = new Window { Content = new ClusterDetailView { DataContext = detail } };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = ClusterDetail.LogsTab;
                Dispatcher.UIThread.RunJobs();
                var list = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Classes.Contains("log"));
                return (detail.SelectedTab, list.DataContext, detail.Logs);
            }
            finally { window.Close(); }
        }, CancellationToken.None);

        Assert.Equal(ClusterDetail.LogsTab, tab);
        Assert.Same(own, context);
    }

    [Fact]
    public async Task The_storage_tab_reads_the_volumes_when_picked_and_a_stopped_cluster_says_to_start_it()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ClusterDetailViewTests).Assembly);
        var (rows, note, stoppedNote, reads) = await session.Dispatch(() =>
        {
            var shell = new ShellViewModel();
            var reads = 0;
            var running = new KindCluster("dev", [new KindNode("dev-control-plane", "control-plane", "running")], "v1.33.1", 6443);
            using var detail = new ClusterDetail(shell.Clusters, running, shell.Containers, () => { })
            {
                ReadVolumes = () => { reads++; return Task.FromResult(ClusterVolumes.Parse(ClusterVolumesTests.Fixture)); },
            };
            detail.SelectedTab = ClusterDetail.StorageTab;
            var stopped = new KindCluster("old", [new KindNode("old-control-plane", "control-plane", "exited")], "v1.33.1", null);
            using var idle = new ClusterDetail(shell.Clusters, stopped, shell.Containers, () => { })
            {
                ReadVolumes = () => { reads++; return Task.FromResult<IReadOnlyList<ClusterVolume>>([]); },
            };
            idle.SelectedTab = ClusterDetail.StorageTab;
            return (detail.Volumes.Select(v => v.Title).ToList(), detail.StorageNote, idle.StorageNote, reads);
        }, CancellationToken.None);

        Assert.Equal(["default/db", "shop/cache", "shop/logs", "shop/uploads", "by-hand"], rows);
        Assert.Equal("", note);
        Assert.Contains("Start the cluster", stoppedNote);
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task The_detail_gives_the_copy_buttons_the_clipboard()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ClusterDetailViewTests).Assembly);
        var copy = await session.Dispatch(() =>
        {
            var shell = new ShellViewModel();
            var cluster = new KindCluster("dev", [new KindNode("dev-control-plane", "control-plane", "running")], "v1.33.1", 6443);
            using var detail = new ClusterDetail(shell.Clusters, cluster, shell.Containers, () => { });
            _ = new ClusterDetailView { DataContext = detail };
            return shell.Clusters.CopyText;
        }, CancellationToken.None);

        Assert.NotNull(copy);
    }
}
