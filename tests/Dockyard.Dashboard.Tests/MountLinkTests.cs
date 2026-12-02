using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Controls;
using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Parts.Files;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Engine.Transport;
using Dockyard.Hosts;

namespace Dockyard.Dashboard.Tests;

// #409: a container's mounts lead to the volume's files or to the bind mount's folder on this computer, from the Inspect
// tab and from the mount points in the Files tab.
[Trait("Kind", "Unit")]
[Trait("Kind", "Ui")]
[Trait("Component", "PathLinks")]
public sealed class MountLinkTests
{
    [Theory]
    [InlineData(HostOs.Windows, EngineId.Linux, EndpointKind.NamedPipe, false, "/mnt/c/Users/me/site", @"C:\Users\me\site")]
    [InlineData(HostOs.Windows, EngineId.Linux, EndpointKind.NamedPipe, false, "/mnt/d", @"D:\")]
    [InlineData(HostOs.Windows, EngineId.Linux, EndpointKind.NamedPipe, false, "/srv/site", @"\\wsl.localhost\dockyard\srv\site")]
    [InlineData(HostOs.Windows, EngineId.Linux, EndpointKind.NamedPipe, false, "/c/Users/me/Downloads/dockyard-sample/html", @"C:\Users\me\Downloads\dockyard-sample\html")]
    [InlineData(HostOs.Windows, EngineId.Linux, EndpointKind.NamedPipe, false, "/D/data", @"D:\data")]
    [InlineData(HostOs.Windows, EngineId.Linux, EndpointKind.NamedPipe, false, "/c", @"C:\")]
    [InlineData(HostOs.Windows, EngineId.Linux, EndpointKind.NamedPipe, false, "/c/../etc", null)]
    [InlineData(HostOs.Windows, EngineId.Linux, EndpointKind.NamedPipe, false, "/cd/site", @"\\wsl.localhost\dockyard\cd\site")]
    [InlineData(HostOs.Windows, EngineId.Linux, EndpointKind.NamedPipe, false, "/srv/../etc", null)]
    [InlineData(HostOs.Windows, EngineId.Windows, EndpointKind.NamedPipe, true, @"C:\data\site", @"C:\data\site")]
    [InlineData(HostOs.Windows, EngineId.Windows, EndpointKind.NamedPipe, true, @"C:\data\..\x", null)]
    [InlineData(HostOs.Windows, null, EndpointKind.Tcp, false, "/srv/site", null)]
    [InlineData(HostOs.Linux, null, EndpointKind.Unix, false, "/srv/site", "/srv/site")]
    [InlineData(HostOs.Linux, null, EndpointKind.Tcp, false, "/srv/site", null)]
    [InlineData(HostOs.MacOS, EngineId.Linux, EndpointKind.Unix, false, "/Users/me/site", "/Users/me/site")]
    [InlineData(HostOs.MacOS, EngineId.Linux, EndpointKind.Unix, false, "/opt/site", null)]
    public void A_bind_source_is_a_folder_here_only_where_this_computer_can_see_it(HostOs host, EngineId? engine, EndpointKind endpoint, bool windows, string source, string? expected) =>
        Assert.Equal(expected, HostFolder.For(host, engine, endpoint, windows, source));

    static ContainerInspect Box(string bindSource) => new()
    {
        Id = "abc",
        Name = "/web",
        Config = new ContainerConfig { Image = "nginx" },
        Mounts =
        [
            new MountPoint { Type = "volume", Name = "data", Source = "/var/lib/docker/volumes/data/_data", Destination = "/data", RW = true },
            new MountPoint { Type = "bind", Source = bindSource, Destination = "/site/", RW = false },
            new MountPoint { Type = "tmpfs", Source = "", Destination = "/scratch", RW = true },
        ],
    };

    [Fact]
    public void Mounts_link_the_volume_and_a_bind_source_that_is_here_and_leave_the_rest_plain()
    {
        var mounts = new InspectViewModel(Box("/srv/site"), s => s == "/srv/site" ? "/srv/site" : null).Sections.Single(s => s.Title == "Mounts").Items;

        Assert.Equal(["data", " (volume, rw)"], mounts[0].Parts.Select(p => p.Text));
        Assert.Equal(new ContainerLink(ContainerLinkKind.Volume, "data"), mounts[0].Parts[0].Link);
        Assert.Equal(new ContainerLink(ContainerLinkKind.HostFolder, "/srv/site"), mounts[1].Parts[0].Link);
        Assert.Equal("/srv/site (bind, ro)", mounts[1].Value);
        Assert.All(mounts[2].Parts, p => Assert.False(p.IsLink));

        var elsewhere = new InspectViewModel(Box("/srv/site")).Sections.Single(s => s.Title == "Mounts").Items;
        Assert.False(elsewhere[1].Parts[0].IsLink);

        var marks = InspectViewModel.MountMarks(Box("/srv/site"), _ => null);
        Assert.Equal(["/data", "/scratch", "/site"], marks.Keys.Order());
        Assert.Equal("volume: data", marks["/data"].Text);
        Assert.Equal("bind: /srv/site", marks["/site"].Text);
        Assert.Null(marks["/site"].Link);
        Assert.Equal("tmpfs", marks["/scratch"].Text);
    }

    sealed class Folder : IFileSource
    {
        public string Root => "/";
        public bool CanWrite => false;
        public Task<IReadOnlyList<FileEntry>> ListAsync(string directory, IProgress<string> status, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<FileEntry>>(directory == "/"
                ? [new("data", true, 0, null, DateTimeOffset.UnixEpoch, default, 0, 0), new("etc", true, 0, null, DateTimeOffset.UnixEpoch, default, 0, 0)]
                : []);
        public Task<FileContent> ReadAsync(string path, int maxBytes, CancellationToken ct) => throw new NotSupportedException();
        public Task SaveToAsync(string path, Stream destination, CancellationToken ct) => throw new NotSupportedException();
        public Task WriteAsync(string directory, string name, Stream content, FileEntry? like, CancellationToken ct) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public void A_mount_point_in_the_files_is_marked_and_its_mark_opens_what_is_mounted()
    {
        var opened = 0;
        var vm = new FileBrowserViewModel(new Folder(), _ => { });
        vm.EnsureLoaded();
        Assert.All(vm.Rows, r => Assert.False(r.HasMark));

        vm.Marks = new Dictionary<string, FolderMark> { ["/data"] = new("volume: data", "Open this volume's files under Volumes", () => { opened++; return Task.CompletedTask; }) };

        var data = vm.Rows.Single(r => r.Name == "data");
        Assert.Equal("volume: data", data.Mark?.Text);
        Assert.False(vm.Rows.Single(r => r.Name == "etc").HasMark);
        vm.OpenMarkCommand.Execute(data.Mark);
        Assert.Equal(1, opened);

        Assert.False(vm.HasCurrentMark);
        vm.Selected = data;
        Assert.Equal("/data", vm.Directory);
        Assert.Equal("volume: data", vm.CurrentMark?.Text);
        Assert.False(vm.OpenMarkCommand.CanExecute(new FolderMark("tmpfs", "In memory only")));
    }

    // The engine as far as the container's details and the Volumes section ask it.
    internal sealed class Engine(ContainerInspect box, bool windows) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            if (path == "_ping")
            {
                var ping = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("OK") };
                ping.Headers.Add("Api-Version", "1.47");
                ping.Headers.Add("Ostype", windows ? "windows" : "linux");
                return Task.FromResult(ping);
            }
            path = path[(path.IndexOf('/') + 1)..];
            var json = path switch
            {
                "containers/abc/json" => JsonSerializer.Serialize(box, ContainerJson.Default.ContainerInspect),
                "volumes" => """{"Volumes":[{"Name":"other","Driver":"local","Mountpoint":"/x"},{"Name":"data","Driver":"local","Mountpoint":"/y"}]}""",
                "system/df" => "{}",
                _ => null,
            };
            return Task.FromResult(json is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"message\":\"not here\"}", Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    internal static void Set(object target, string member, object? value)
    {
        var type = target.GetType();
        if (type.GetField(member, BindingFlags.Instance | BindingFlags.NonPublic) is { } field) field.SetValue(target, value);
        else type.GetProperty(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(target, value);
    }

    internal static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Assert.True(done());
    }

    // Clicks the middle of the first character of the linked part, as a person would.
    internal static void Click(Window window, LinkedText text, TextPart part)
    {
        var index = 0;
        foreach (var p in text.Parts!)
        {
            if (ReferenceEquals(p, part)) break;
            index += p.Text.Length;
        }
        var box = text.TextLayout.HitTestTextPosition(index);
        var at = text.TranslatePoint(new Point(box.X + 2 + text.Padding.Left, box.Center.Y + text.Padding.Top), window)!.Value;
        window.MouseMove(at);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public Task Clicking_a_mount_in_Inspect_opens_the_volume_s_files_or_the_bind_mount_s_folder() => HeadlessUi.Run(async () =>
    {
        var windows = OperatingSystem.IsWindows();
        var here = Directory.CreateTempSubdirectory("dockyard-bind").FullName;
        try
        {
            var shell = TestShell.New();
            Set(shell.Session, "client", new DockerClient(DockerEndpoint.Parse(windows ? "npipe:////./pipe/docker_engine" : "unix:///nonexistent.sock"), new Engine(Box(here), windows)));
            Set(shell.Session, "State", SessionState.Connected);
            var item = new ContainerItem("abc");
            item.Update(new ContainerSummary { Id = "abc", Names = ["/web"], State = "exited", Image = "nginx" });
            List<string> errors = [];
            List<string> opened = [];
            var detail = new ContainerDetailViewModel(shell.Containers, shell.Session, item, errors.Add, windows ? HostOs.Windows : HostOs.Linux) { FolderOpener = opened.Add, SelectedTab = 2 };
            var window = new Window { Width = 700, Height = 800, Content = new ContainerDetailView { DataContext = detail } };
            window.Show();
            try
            {
                await Until(() => detail.Inspect is not null);
                Dispatcher.UIThread.RunJobs();
                var texts = window.GetVisualDescendants().OfType<LinkedText>().ToList();
                var volume = texts.Single(t => t.Parts!.Any(p => p.Link is ContainerLink { Kind: ContainerLinkKind.Volume }));
                var bind = texts.Single(t => t.Parts!.Any(p => p.Link is ContainerLink { Kind: ContainerLinkKind.HostFolder }));

                Click(window, bind, bind.Parts![0]);
                Assert.Equal([here], opened);

                Click(window, volume, volume.Parts![0]);
                var volumes = (VolumesViewModel)shell.Sections.Single(s => s.Title == "Volumes").Content;
                await Until(() => volumes.Selected?.Name == "data");
                Assert.Same(volumes, shell.CurrentSection.Content);
                Assert.Equal(VolumesViewModel.FilesTab, volumes.SelectedTab);

                Assert.Equal("volume: data", detail.Files!.Marks["/data"].Text);
                Assert.Equal($"bind: {here}", detail.Files.Marks["/site"].Text);
                opened.Clear();
                detail.Files.OpenMarkCommand.Execute(detail.Files.Marks["/site"]);
                Assert.Equal([here], opened);
            }
            finally
            {
                window.Close();
                detail.Dispose();
            }
        }
        finally { Directory.Delete(here, recursive: true); }
    });
}
