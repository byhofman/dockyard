using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Parts.Files;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Engine.Transport;

namespace Dockyard.Dashboard.Tests;

// The screens of the image and volume files, drawn by the real views over fictive data: the prototype for a dashboard
// that has no prototype mode. Every run checks they render; with DOCKYARD_SCREENSHOTS set they are also saved there.
public sealed partial class PrototypeScreens
{
    static readonly DateTimeOffset When = new(2026, 11, 3, 9, 30, 0, TimeSpan.Zero);

    static FileEntry Dir(string name, long size) => new(name, true, size, null, When, default, 0, 0);
    static FileEntry File(string name, long size, string? link = null) => new(name, false, size, link, When, default, 0, 0);

    sealed class FakeSource(string root, bool canWrite, Dictionary<string, FileEntry[]> folders, Dictionary<string, string> texts) : IFileSource
    {
        public string Root => root;
        public bool CanWrite => canWrite;
        public Task<IReadOnlyList<FileEntry>> ListAsync(string directory, IProgress<string> status, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<FileEntry>>(folders[directory]);
        public Task<FileContent> ReadAsync(string path, int maxBytes, CancellationToken ct) =>
            Task.FromResult(new FileContent(System.Text.Encoding.UTF8.GetBytes(texts[path]), false, File(path[(path.LastIndexOf('/') + 1)..], texts[path].Length)));
        public Task SaveToAsync(string path, Stream destination, CancellationToken ct) => Task.CompletedTask;
        public Task WriteAsync(string directory, string name, Stream content, FileEntry? like, CancellationToken ct) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    static FakeSource ImageFiles() => new("/", false, new()
    {
        ["/"] = [Dir("app", 48_200_000), Dir("bin", 1_100_000), Dir("etc", 412_000), Dir("usr", 61_000_000), Dir("var", 2_300_000)],
        ["/app"] = [Dir("wwwroot", 3_900_000), File("Contoso.Web.dll", 1_240_000), File("Contoso.Web.deps.json", 18_400), File("appsettings.json", 642)],
    }, new()
    {
        ["/app/appsettings.json"] = "{\n  \"Logging\": { \"LogLevel\": { \"Default\": \"Information\" } },\n  \"AllowedHosts\": \"*\",\n  \"Shop\": { \"Name\": \"Contoso Coffee\", \"Currency\": \"EUR\" }\n}\n",
    });

    static FakeSource VolumeFiles() => new("/volume", false, new()
    {
        ["/volume"] = [Dir("pgdata", 0), File("PG_VERSION", 3), File("northwind-export.sql", 2_400_000)],
    }, new() { ["/volume/PG_VERSION"] = "17\n" });

    static void Set(object target, string member, object? value)
    {
        var type = target.GetType();
        if (type.GetField(member, BindingFlags.Instance | BindingFlags.NonPublic) is { } field) field.SetValue(target, value);
        else type.GetProperty(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(target, value);
    }

    static void Call(object target, string method) =>
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, []);

    static EngineSession Session(string context, string endpoint)
    {
        var session = new EngineSession();
        Set(session, "client", new DockerClient(DockerEndpoint.Parse(endpoint)));
        Set(session, "ContextName", context);
        return session;
    }

    // Any container starting or stopping rebuilds the rows; that must not close what is being looked at.
    [Fact]
    public async Task Files_stay_open_when_the_rows_are_rebuilt_and_close_for_another_item()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(PrototypeScreens).Assembly);
        await session.Dispatch(() =>
        {
            var vm = new VolumesViewModel(new ShellViewModel(), Session("dockyard", "unix:///nonexistent.sock"));
            Set(vm, "volumes", new List<Volume> { new() { Name = "contoso-db", Driver = "local" }, new() { Name = "fabrikam", Driver = "local" } });
            Call(vm, "Recompute");
            vm.Selected = vm.Rows[0];
            Set(vm, "Files", new FileBrowserViewModel(VolumeFiles(), _ => { }));
            vm.SelectedTab = VolumesViewModel.FilesTab;
            Call(vm, "Recompute");
            Assert.True(vm.HasFiles);
            vm.Selected = vm.Rows[1];
            Assert.False(vm.HasFiles);
            Assert.Equal(0, vm.SelectedTab);

            var images = new ImagesViewModel(new ShellViewModel(), Session("dockyard", "unix:///nonexistent.sock"));
            Set(images, "images", new List<ImageSummary> { new() { Id = "sha256:" + new string('a', 64), RepoTags = ["contoso/web:2.4"] }, new() { Id = "sha256:" + new string('b', 64), RepoTags = ["fabrikam/worker:1.0"] } });
            Call(images, "Recompute");
            images.Selected = images.Rows[0];
            Set(images, "Files", new FileBrowserViewModel(ImageFiles(), _ => { }));
            images.SelectedTab = ImagesViewModel.FilesTab;
            Call(images, "Recompute");
            Assert.True(images.HasFiles);
            images.Selected = images.Rows[1];
            Assert.False(images.HasFiles);
            Assert.Equal(0, images.SelectedTab);
        }, TestContext.Current.CancellationToken);
    }

    const string ScanJson = """
        {"matches":[
          {"vulnerability":{"id":"CVE-2026-107891","severity":"High","fix":{"versions":["1.2.5-r4"],"state":"fixed"}},"artifact":{"name":"musl","version":"1.2.5-r3","type":"apk"}},
          {"vulnerability":{"id":"GHSA-4x2p-9qv7-3m8c","severity":"Critical","fix":{"versions":["4.17.21"],"state":"fixed"}},"artifact":{"name":"lodash","version":"4.17.15","type":"npm"}},
          {"vulnerability":{"id":"CVE-2025-60876","severity":"Medium","fix":{"versions":[],"state":""}},"artifact":{"name":"busybox","version":"1.36.1-r31","type":"apk"}},
          {"vulnerability":{"id":"CVE-2024-5535","severity":"Low","fix":{"versions":["3.3.1-r1"],"state":"fixed"}},"artifact":{"name":"libssl3","version":"3.3.1-r0","type":"apk"}}
        ]}
        """;

    static ImagesViewModel ScannableImages(ShellViewModel shell, List<IReadOnlyList<string>> calls, int exit = 0, string output = ScanJson, string error = "")
    {
        var vm = new ImagesViewModel(shell, Session("linux", "unix:///nonexistent.sock"))
        {
            Scans = new ImageScans(Directory.CreateTempSubdirectory("dockyard-scans-test-").FullName),
        };
        Set(vm, "images", new List<ImageSummary>
        {
            new() { Id = "sha256:3f1c9a7be2d4" + new string('0', 52), RepoTags = ["contoso/web:2.4"], Size = 116_000_000, Created = When.ToUnixTimeSeconds() },
            new() { Id = "sha256:8b20e4c1aa90" + new string('0', 52), RepoTags = ["fabrikam/worker:1.0"], Size = 74_500_000, Created = When.AddDays(-9).ToUnixTimeSeconds() },
        });
        Call(vm, "Recompute");
        vm.Docker = args =>
        {
            calls.Add(args);
            return Task.FromResult(args.Contains("volume") ? (0, "[]", "") : args[^1] == "update" ? (0, "", "") : (exit, output, error));
        };
        vm.Selected = vm.Rows[0];
        return vm;
    }

    [Fact]
    public async Task A_scan_shows_its_counts_on_the_scan_tab_and_filters_by_severity()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(PrototypeScreens).Assembly);
        await session.Dispatch(() =>
        {
            List<IReadOnlyList<string>> calls = [];
            var opened = new List<string>();
            var vm = ScannableImages(new ShellViewModel { OpenUrl = opened.Add }, calls);
            vm.ScanCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(VulnerabilityScanner.UpdateArgs("linux"), calls[^2]);
            Assert.Equal(VulnerabilityScanner.ScanArgs("linux", "contoso/web:2.4"), calls[^1]);
            Assert.Equal(ImagesViewModel.ScanTab, vm.SelectedTab);
            var scan = vm.Scan!;
            Assert.True(scan.HasReport);
            Assert.Equal("Scanned just now", scan.ScannedText);
            Assert.Equal("1 critical, 1 high, 1 medium, 1 low", scan.Summary);
            Assert.Equal(["All 4", "Critical 1", "High 1", "Medium 1", "Low 1"], scan.Filters.Select(f => f.Text));
            Assert.Equal(["lodash", "musl", "busybox", "libssl3"], scan.Rows.Select(r => r.Item.Package));

            var high = scan.Filters.Single(f => f.Severity == Severity.High);
            high.Pick.Execute(high);
            Assert.Equal(["musl"], scan.Rows.Select(r => r.Item.Package));
            Assert.True(scan.Filters.Single(f => f.Severity == Severity.High).IsSelected);
            Assert.Equal("1.2.5-r3 → 1.2.5-r4", scan.Rows[0].Versions);
            scan.OpenCommand.Execute(scan.Rows[0]);
            Assert.Equal(["https://nvd.nist.gov/vuln/detail/CVE-2026-107891"], opened);

        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_scan_is_kept_for_its_image_and_shown_again_when_the_image_is_picked_again()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(PrototypeScreens).Assembly);
        await session.Dispatch(() =>
        {
            List<IReadOnlyList<string>> calls = [];
            var vm = ScannableImages(new ShellViewModel(), calls);
            vm.ScanCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            vm.Selected = vm.Rows[1];
            Assert.Equal(ImagesViewModel.ScanTab, vm.SelectedTab);
            Assert.True(vm.Scan!.IsUnscanned);
            Assert.False(vm.Scan.HasReport);

            var scans = calls.Count;
            vm.Selected = vm.Rows[0];
            Assert.True(vm.Scan!.HasReport);
            Assert.Equal("1 critical, 1 high, 1 medium, 1 low", vm.Scan.Summary);
            Assert.Equal("Scanned just now", vm.Scan.ScannedText);
            Assert.Equal(scans, calls.Count);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_scan_that_fails_says_the_scanners_last_line()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(PrototypeScreens).Assembly);
        await session.Dispatch(() =>
        {
            var vm = ScannableImages(new ShellViewModel(), [], exit: 1, output: "", error: "[0001]  WARN unrelated\n[0015] ERROR could not fetch image\n");
            vm.ScanCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("contoso/web:2.4 could not be scanned: could not fetch image", vm.Scan!.Error);
            Assert.False(vm.Scan.IsScanning);
        }, TestContext.Current.CancellationToken);
    }

    public static TheoryData<string> Screens => new() { "image-details", "image-scan", "image-files", "image-file-open", "volume-mac", "volume-windows", "volume-linux", "volume-files" };

    [Theory]
    [MemberData(nameof(Screens))]
    public async Task Screen_renders(string name)
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(PrototypeScreens).Assembly);
        await session.Dispatch(() =>
        {
            var shell = new ShellViewModel();
            Control view;
            if (name == "image-scan")
            {
                var vm = ScannableImages(shell, []);
                vm.ScanCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                view = new ImagesView { DataContext = vm };
            }
            else if (name.StartsWith("image", StringComparison.Ordinal))
            {
                var vm = new ImagesViewModel(shell, Session("dockyard", "unix:///nonexistent.sock"));
                Set(vm, "images", new List<ImageSummary>
                {
                    new() { Id = "sha256:3f1c9a7be2d4" + new string('0', 52), RepoTags = ["contoso/web:2.4"], Size = 116_000_000, Created = When.ToUnixTimeSeconds() },
                    new() { Id = "sha256:8b20e4c1aa90" + new string('0', 52), RepoTags = ["fabrikam/worker:1.0"], Size = 74_500_000, Created = When.AddDays(-9).ToUnixTimeSeconds() },
                    new() { Id = "sha256:c4d5e6f7a8b9" + new string('0', 52), RepoTags = ["northwind/db-tools:latest"], Size = 9_800_000, Created = When.AddDays(-30).ToUnixTimeSeconds() },
                });
                Call(vm, "Recompute");
                vm.Selected = vm.Rows[0];
                if (name != "image-details")
                {
                    var files = new FileBrowserViewModel(ImageFiles(), _ => { });
                    Set(vm, "Files", files);
                    vm.SelectedTab = ImagesViewModel.FilesTab;
                    files.EnsureLoaded();
                    Dispatcher.UIThread.RunJobs();
                    Dispatcher.UIThread.RunJobs();
                    var app = files.Rows.First(r => r.Name == "app");
                    files.Selected = app;
                    Dispatcher.UIThread.RunJobs();
                    if (name == "image-file-open") files.Selected = files.Rows.First(r => r.Name == "appsettings.json");
                    Dispatcher.UIThread.RunJobs();
                }
                view = new ImagesView { DataContext = vm };
            }
            else
            {
                var (host, context, endpoint) = name switch
                {
                    "volume-windows" => (HostOs.Windows, "linux", "npipe:////./pipe/dockyard_linux"),
                    "volume-linux" => (HostOs.Linux, "default", "unix:///var/run/docker.sock"),
                    _ => (HostOs.MacOS, "dockyard", "unix:///nonexistent.sock"),
                };
                var vm = new VolumesViewModel(shell, Session(context, endpoint)) { Host = host };
                Set(vm, "volumes", new List<Volume>
                {
                    new() { Name = "contoso-db", Driver = "local", Mountpoint = "/var/lib/docker/volumes/contoso-db/_data" },
                    new() { Name = "fabrikam-uploads", Driver = "local", Mountpoint = "/var/lib/docker/volumes/fabrikam-uploads/_data" },
                });
                Call(vm, "Recompute");
                vm.Selected = vm.Rows[0];
                if (name == "volume-files")
                {
                    var files = new FileBrowserViewModel(VolumeFiles(), _ => { }, () => Task.CompletedTask);
                    Set(vm, "Files", files);
                    vm.SelectedTab = VolumesViewModel.FilesTab;
                    files.EnsureLoaded();
                    Dispatcher.UIThread.RunJobs();
                }
                view = new VolumesView { DataContext = vm };
            }

            var window = new Window { Width = 1100, Height = 640, Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            if (Environment.GetEnvironmentVariable("DOCKYARD_SCREENSHOTS") is { Length: > 0 } folder)
            {
                Directory.CreateDirectory(folder);
                window.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"));
            }
            window.Close();
        }, TestContext.Current.CancellationToken);
    }
}
