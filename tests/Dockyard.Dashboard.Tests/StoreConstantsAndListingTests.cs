using System.Net;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Controls;
using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Features.Files;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Engine.Transport;

namespace Dockyard.Dashboard.Tests;

// #317: the sparklines hold the store's history and the disk categories prune by their kind; #318: a newer folder
// listing is never failed by the one it replaced.
public sealed class StoreConstantsAndListingTests
{
    static Task Ui(Func<Task> test) =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(StoreConstantsAndListingTests).Assembly).Dispatch(test, TestContext.Current.CancellationToken);

    [Fact]
    public void A_sparkline_right_aligns_a_filling_history_and_never_draws_left_of_itself()
    {
        Assert.Equal((300.0, 10.0), Sparkline.Layout(590, 60, 30));
        Assert.Equal((0.0, 10.0), Sparkline.Layout(590, 60, 60));
        var (start, step) = Sparkline.Layout(590, 60, 120);
        Assert.Equal(0, start);
        Assert.Equal(590, step * 119, 6);
        Assert.Equal((0.0, 590.0 / 9), Sparkline.Layout(590, 0, 10));
    }

    [Fact]
    public Task The_container_s_charts_hold_as_many_samples_as_the_store_keeps() => Ui(() =>
    {
        var shell = new ShellViewModel(new RecordingSetup(), new ToolCheck(_ => Task.FromResult(true)));
        var item = new ContainerItem("abc");
        item.Update(new ContainerSummary { Id = "abc", Names = ["/web"], State = "running", Image = "alpine" });
        for (var i = 0; i < ContainerItem.HistoryLength + 15; i++) item.ApplyUsage(new ContainerUsage(i, (ulong)i, 0));
        var detail = new ContainerDetailViewModel(shell.Containers, shell.Session, item, _ => { }) { SelectedTab = 3 };
        var window = new Window { Width = 500, Height = 800, Content = new ContainerDetailView { DataContext = detail } };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var charts = window.GetVisualDescendants().OfType<Sparkline>().ToList();
            Assert.Equal(2, charts.Count);
            Assert.All(charts, c => Assert.Equal(ContainerItem.HistoryLength, c.Slots));
            Assert.Equal(ContainerItem.HistoryLength, item.CpuHistory.Length);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == $"Last {ContainerItem.HistoryLength} seconds. Stats are only collected while this window is open.");
        }
        finally
        {
            window.Close();
            detail.Dispose();
        }
        return Task.CompletedTask;
    });

    sealed class PruneEngine : HttpMessageHandler
    {
        public readonly List<string> Asked = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            if (path == "_ping")
            {
                var ping = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("OK") };
                ping.Headers.Add("Api-Version", "1.47");
                ping.Headers.Add("Ostype", "linux");
                return Task.FromResult(ping);
            }
            path = path[(path.IndexOf('/') + 1)..];
            Asked.Add(path);
            var reclaimed = path switch
            {
                "containers/prune" => 1,
                "images/prune" => 20,
                "volumes/prune" => 300,
                "build/prune" => 4000,
                _ => -1,
            };
            return Task.FromResult(reclaimed < 0
                ? new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"message\":\"no\"}", Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{{\"SpaceReclaimed\":{reclaimed}}}", Encoding.UTF8, "application/json") });
        }
    }

    [Fact]
    public async Task Every_disk_category_prunes_its_own_kind_and_clean_everything_takes_every_kind_containers_first()
    {
        var engine = new PruneEngine();
        var client = new DockerClient(DockerEndpoint.Parse("unix:///nonexistent.sock"), engine);
        Dictionary<DiskKind, long> reclaimed = [];
        foreach (var kind in Enum.GetValues<DiskKind>()) reclaimed[kind] = await DiskViewModel.Prune(client, kind);

        Assert.Equal(new Dictionary<DiskKind, long> { [DiskKind.Containers] = 1, [DiskKind.Images] = 20, [DiskKind.Volumes] = 300, [DiskKind.BuildCache] = 4000 }, reclaimed);
        Assert.Equal(DiskKind.Containers, Enum.GetValues<DiskKind>()[0]);
        Assert.Equal(["containers/prune", "images/prune", "volumes/prune", "build/prune"], engine.Asked.Where(p => p.EndsWith("prune", StringComparison.Ordinal)));

        var categories = DiskSummary.From(new SystemDf(), []);
        Assert.Equal(Enum.GetValues<DiskKind>().Order(), categories.Select(c => c.Kind).Order());
        Assert.Equal(["Images", "Containers", "Volumes", "Build cache"], categories.Select(c => c.Name));
    }

    // A whole-tree read that waits until it is let go, and counts how often it was started.
    sealed class GatedSource : IFileSource
    {
        readonly ArchiveTree tree;
        public readonly TaskCompletionSource Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Reads;
        public bool FailFirst;

        public GatedSource()
        {
            tree = new ArchiveTree(async (status, ct) =>
            {
                Reads++;
                if (FailFirst && Reads == 1) throw new IOException("the engine went away");
                status.Report("Reading the files…");
                await Gate.Task.WaitAsync(ct);
                return await FileTree.ReadAsync(Tar(), new Progress<long>(), ct);
            });
        }

        static MemoryStream Tar()
        {
            var stream = new MemoryStream();
            using (var writer = new System.Formats.Tar.TarWriter(stream, leaveOpen: true))
            {
                writer.WriteEntry(new System.Formats.Tar.PaxTarEntry(System.Formats.Tar.TarEntryType.Directory, "app/"));
                var file = new System.Formats.Tar.PaxTarEntry(System.Formats.Tar.TarEntryType.RegularFile, "app/web.dll") { DataStream = new MemoryStream([1, 2, 3]) };
                writer.WriteEntry(file);
                writer.WriteEntry(new System.Formats.Tar.PaxTarEntry(System.Formats.Tar.TarEntryType.RegularFile, "hosts") { DataStream = new MemoryStream([1]) });
            }
            stream.Position = 0;
            return stream;
        }

        public string Root => "/";
        public bool CanWrite => false;
        public async Task<IReadOnlyList<FileEntry>> ListAsync(string directory, IProgress<string> status, CancellationToken ct) =>
            (await tree.Get(status, ct)).List(directory) ?? throw new DirectoryNotFoundException(directory);
        public Task<FileContent> ReadAsync(string path, int maxBytes, CancellationToken ct) => throw new NotSupportedException();
        public Task SaveToAsync(string path, Stream destination, CancellationToken ct) => Task.CompletedTask;
        public Task WriteAsync(string directory, string name, Stream content, FileEntry? like, CancellationToken ct) => Task.CompletedTask;
        public void Forget() => tree.Forget();
        public ValueTask DisposeAsync()
        {
            tree.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public Task A_folder_clicked_while_the_whole_tree_is_still_read_is_listed_when_the_read_is_done() => Ui(async () =>
    {
        var source = new GatedSource();
        List<string> errors = [];
        using var vm = new FileBrowserViewModel(source, errors.Add);
        vm.EnsureLoaded();
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.Busy);

        vm.GoCommand.Execute(new Crumb("app", "/app", true));
        Dispatcher.UIThread.RunJobs();
        source.Gate.SetResult();
        for (var i = 0; i < 100 && vm.Busy; i++)
        {
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Empty(errors);
        Assert.False(vm.Busy);
        Assert.Equal("/app", vm.Directory);
        Assert.Equal(["web.dll"], vm.Rows.Select(r => r.Name));
        Assert.Equal(1, source.Reads);
    });

    [Fact]
    public async Task A_listing_cancelled_by_a_newer_one_stops_waiting_but_not_the_read_and_a_failed_read_is_tried_again()
    {
        foreach (var real in new[] { typeof(ContainerFileSource), typeof(ImageFileSource) })
            Assert.Contains(real.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic), f => f.FieldType == typeof(ArchiveTree));

        var source = new GatedSource { FailFirst = true };
        await Assert.ThrowsAsync<IOException>(() => source.ListAsync("/", new Progress<string>(), CancellationToken.None));

        using var first = new CancellationTokenSource();
        var older = source.ListAsync("/", new Progress<string>(), first.Token);
        var newer = source.ListAsync("/app", new Progress<string>(), CancellationToken.None);
        first.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => older);
        source.Gate.SetResult();
        Assert.Equal(["web.dll"], (await newer).Select(e => e.Name));
        Assert.Equal(2, source.Reads);

        Assert.Equal(["app", "hosts"], (await source.ListAsync("/", new Progress<string>(), CancellationToken.None)).Select(e => e.Name).Order());
        Assert.Equal(2, source.Reads);
        source.Forget();
        await source.ListAsync("/", new Progress<string>(), CancellationToken.None);
        Assert.Equal(3, source.Reads);
    }
}
