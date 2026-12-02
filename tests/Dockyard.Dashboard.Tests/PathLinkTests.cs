using System.Formats.Tar;
using System.Net;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Controls;
using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Parts.Files;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Engine.Transport;

namespace Dockyard.Dashboard.Tests;

// #410: absolute paths in a container's details link to the file or folder when it is there in the container; a file
// opens as a read-only copy that is never written back, a folder in the Files tab.
[Trait("Kind", "Unit")]
[Trait("Kind", "Ui")]
[Trait("Component", "PathLinks")]
public sealed class PathLinkTests
{
    public static TheoryData<string, string[]> Values => new()
    {
        { "/etc/kubernetes/admin.conf", ["/etc/kubernetes/admin.conf"] },
        { "/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin", ["/usr/local/sbin", "/usr/local/bin", "/usr/sbin", "/usr/bin", "/sbin", "/bin"] },
        { "-Xmx512m -Djava.io.tmpdir=/tmp/java --config=/etc/app.yaml", ["/tmp/java", "/etc/app.yaml"] },
        { "nginx -g daemon off; -c /etc/nginx/nginx.conf.", ["/etc/nginx/nginx.conf"] },
        { "[\"/docker-entrypoint.sh\",'/run/secrets/token']", ["/docker-entrypoint.sh", "/run/secrets/token"] },
        { "/var/lib/data/", ["/var/lib/data"] },
        { "https://github.com/byhofman/dockyard/tree/main", [] },
        { "see redis://cache:6379/0 and file:///etc/hosts", [] },
        { "docker.io/library/nginx:1.27", [] },
        { "application/json", [] },
        { "3/4 done", [] },
        { "/", [] },
        { "//server/share", [] },
        { "$HOME/.kube/config:/etc/*.conf:/opt/{a,b}", [] },
        { @"C:\ProgramData\app", [] },
        { "", [] },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void Absolute_paths_are_found_and_urls_and_other_slashes_are_not(string value, string[] paths)
    {
        var found = PathLinks.Find(value);
        Assert.Equal(paths, found.Select(s => s.Path));
        Assert.All(found, s => Assert.Equal(s.Path, value.Substring(s.Start, s.Length)));
    }

    static PathStat Dir(string name) => new(name, 0, (1u << 31) | 0x1ed, null);
    static PathStat File(string name) => new(name, 10, 0x1a4, null);
    static PathStat Link(string name, string target) => new(name, 0, (1u << 27) | 0x1ff, target);

    [Fact]
    public async Task Only_paths_that_are_there_count_and_a_link_counts_as_what_it_points_to()
    {
        var stats = new Dictionary<string, PathStat>
        {
            ["/etc/app.conf"] = File("app.conf"),
            ["/usr/bin"] = Dir("bin"),
            ["/bin"] = Link("bin", "/usr/bin"),
            ["/lib/gone"] = Link("gone", "/lib/nowhere"),
        };
        List<string> asked = [];
        var found = await PathProbe.FoldersAsync((path, _) =>
        {
            lock (asked) asked.Add(path);
            if (path == "/broken") throw new DockerException(HttpStatusCode.InternalServerError, "cannot stat in a running Hyper-V container");
            return Task.FromResult(stats.GetValueOrDefault(path));
        }, ["/etc/app.conf", "/usr/bin", "/bin", "/lib/gone", "/missing", "/broken", "/usr/bin"], TestContext.Current.CancellationToken);

        Assert.Equal(new Dictionary<string, bool> { ["/etc/app.conf"] = false, ["/usr/bin"] = true, ["/bin"] = true }, found);
        Assert.Single(asked, "/broken");
        Assert.Equal(2, asked.Count(p => p == "/usr/bin"));
    }

    // The engine for one container: its details, a stat per path in a header, and the archive of a path.
    sealed class Engine(ContainerInspect box, Dictionary<string, PathStat> stats, Dictionary<string, string> files) : HttpMessageHandler
    {
        public readonly List<string> Heads = [];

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
            var wanted = Uri.UnescapeDataString(request.RequestUri.Query.Split("path=").ElementAtOrDefault(1) ?? "");
            if (path == "containers/abc/json")
                return Ok(new StringContent(JsonSerializer.Serialize(box, ContainerJson.Default.ContainerInspect), Encoding.UTF8, "application/json"));
            if (path == "containers/abc/archive" && request.Method == HttpMethod.Head)
            {
                lock (Heads) Heads.Add(wanted);
                if (!stats.TryGetValue(wanted, out var stat)) return NotFound();
                var res = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
                res.Headers.Add("X-Docker-Container-Path-Stat", Convert.ToBase64String(Encoding.UTF8.GetBytes(
                    $$"""{"name":"{{stat.Name}}","size":{{stat.Size}},"mode":{{stat.Mode}},"mtime":"2026-12-01T10:00:00Z","linkTarget":"{{stat.LinkTarget}}"}""")));
                return Task.FromResult(res);
            }
            if (path == "containers/abc/archive") return Ok(new ByteArrayContent(Tar(wanted)));
            return NotFound();
        }

        byte[] Tar(string wanted)
        {
            using var tar = new MemoryStream();
            using (var writer = new TarWriter(tar, TarEntryFormat.Pax, leaveOpen: true))
            {
                if (files.TryGetValue(wanted, out var text))
                    writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, wanted[(wanted.LastIndexOf('/') + 1)..]) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text)) });
                else
                    foreach (var folder in new[] { "usr/", "usr/bin/" }) writer.WriteEntry(new PaxTarEntry(TarEntryType.Directory, folder));
            }
            return tar.ToArray();
        }

        static Task<HttpResponseMessage> Ok(HttpContent content) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });

        static Task<HttpResponseMessage> NotFound() =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"message\":\"Could not find the file\"}", Encoding.UTF8, "application/json") });
    }

    [Fact]
    public async Task The_engine_s_stat_header_says_what_a_path_is()
    {
        var engine = new Engine(new ContainerInspect(), new() { ["/usr/bin"] = Dir("bin"), ["/bin"] = Link("bin", "/usr/bin") }, []);
        using var client = new DockerClient(DockerEndpoint.Parse("unix:///nonexistent.sock"), engine);

        var bin = await client.StatPathAsync("abc", "/usr/bin", TestContext.Current.CancellationToken);
        var link = await client.StatPathAsync("abc", "/bin", TestContext.Current.CancellationToken);

        Assert.True(bin is { Name: "bin", IsDirectory: true, IsLink: false, LinkTarget: null });
        Assert.True(link is { IsDirectory: false, IsLink: true, LinkTarget: "/usr/bin" });
        Assert.Null(await client.StatPathAsync("abc", "/nothing", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_copy_is_read_only_opened_where_the_system_opens_it_and_goes_with_the_details()
    {
        List<string> opened = [];
        var folder = Path.Combine(Path.GetTempPath(), "dockyard-copies-" + Guid.NewGuid().ToString("N")[..8]);
        var copies = new FileCopies((path, to, ct) => to.WriteAsync(Encoding.UTF8.GetBytes("text of " + path), ct).AsTask(), opened.Add) { Folder = folder };

        var first = await copies.OpenAsync("/etc/kubernetes/admin.conf", TestContext.Current.CancellationToken);
        var second = await copies.OpenAsync("/etc/kubernetes/admin.conf", TestContext.Current.CancellationToken);

        Assert.Equal([first, second], opened);
        Assert.NotEqual(first, second);
        Assert.Equal("admin.conf", Path.GetFileName(first));
        Assert.Equal("text of /etc/kubernetes/admin.conf", await System.IO.File.ReadAllTextAsync(first, TestContext.Current.CancellationToken));
        Assert.Throws<UnauthorizedAccessException>(() => System.IO.File.WriteAllText(first, "changed"));

        copies.Dispose();
        Assert.False(Directory.Exists(folder));
    }

    static ContainerInspect Box() => new()
    {
        Id = "abc",
        Name = "/kube",
        Config = new ContainerConfig
        {
            Image = "kindest/node",
            Env = ["KUBECONFIG=/etc/kubernetes/admin.conf", "PATH=/usr/bin:/nowhere/bin", "DOCS=https://example.com/usr/bin"],
            Labels = new() { ["config"] = "/etc/kubernetes/admin.conf" },
        },
        Mounts = [new MountPoint { Type = "volume", Name = "data", Source = "/var/lib/docker/volumes/data/_data", Destination = "/usr/bin", RW = true }],
    };

    [Fact]
    public Task Only_paths_that_are_there_link_and_a_click_opens_a_copy_or_the_folder() => HeadlessUi.Run(async () =>
    {
        var stats = new Dictionary<string, PathStat> { ["/etc/kubernetes/admin.conf"] = File("admin.conf"), ["/usr/bin"] = Dir("bin") };
        var engine = new Engine(Box(), stats, new() { ["/etc/kubernetes/admin.conf"] = "apiVersion: v1\n" });
        var shell = TestShell.New();
        MountLinkTests.Set(shell.Session, "client", new DockerClient(DockerEndpoint.Parse("unix:///nonexistent.sock"), engine));
        var item = new ContainerItem("abc");
        item.Update(new ContainerSummary { Id = "abc", Names = ["/kube"], State = "exited", Image = "kindest/node" });
        List<string> errors = [], infos = [], opened = [];
        var folder = Path.Combine(Path.GetTempPath(), "dockyard-copies-" + Guid.NewGuid().ToString("N")[..8]);
        var detail = new ContainerDetailViewModel(shell.Containers, shell.Session, item, errors.Add, showInfo: infos.Add)
        {
            SelectedTab = 2,
            Copies = new FileCopies((path, to, ct) => ContainerFiles.SaveToAsync(shell.Session.Client!, "abc", path, to, ct), opened.Add) { Folder = folder },
        };
        var window = new Window { Width = 800, Height = 900, Content = new ContainerDetailView { DataContext = detail } };
        window.Show();
        try
        {
            await MountLinkTests.Until(() => detail.Inspect?.Sections.Single(s => s.Title == "Environment").Items[0].Parts.Any(p => p.IsLink) == true);
            var env = detail.Inspect!.Sections.Single(s => s.Title == "Environment").Items;
            Assert.Equal(new ContainerLink(ContainerLinkKind.File, "/etc/kubernetes/admin.conf"), env[0].Parts.Single(p => p.IsLink).Link);
            Assert.Equal(["/usr/bin", ":/nowhere/bin"], env[1].Parts.Select(p => p.Text));
            Assert.Equal(new ContainerLink(ContainerLinkKind.Folder, "/usr/bin"), env[1].Parts[0].Link);
            Assert.All(env[2].Parts, p => Assert.False(p.IsLink));
            Assert.True(detail.Inspect.Sections.Single(s => s.Title == "Labels").Items[0].Parts.Single().IsLink);
            Assert.Equal(new ContainerLink(ContainerLinkKind.Folder, "/usr/bin"), detail.Inspect.Sections.Single(s => s.Title == "Mounts").Items[0].KeyParts.Single().Link);
            Assert.DoesNotContain("/var/lib/docker/volumes/data/_data", engine.Heads);
            Assert.Contains("/nowhere/bin", engine.Heads);

            Dispatcher.UIThread.RunJobs();
            var texts = window.GetVisualDescendants().OfType<LinkedText>().ToList();
            var kubeconfig = texts.First(t => t.Parts!.Any(p => p.Link is ContainerLink { Kind: ContainerLinkKind.File }));
            MountLinkTests.Click(window, kubeconfig, kubeconfig.Parts!.First(p => p.IsLink));
            await MountLinkTests.Until(() => opened.Count == 1);
            Assert.Equal("apiVersion: v1\n", await System.IO.File.ReadAllTextAsync(opened[0]));
            Assert.Contains("not written back", Assert.Single(infos));

            var path = texts.First(t => t.Parts!.Any(p => p.Text == ":/nowhere/bin"));
            MountLinkTests.Click(window, path, path.Parts![0]);
            await MountLinkTests.Until(() => detail.Files?.Directory == "/usr/bin" && !detail.Files.Busy);
            Assert.Equal(ContainerDetailViewModel.FilesTab, detail.SelectedTab);
            Assert.Empty(errors);
        }
        finally
        {
            window.Close();
            detail.Dispose();
        }
        Assert.False(Directory.Exists(folder));
    });
}
