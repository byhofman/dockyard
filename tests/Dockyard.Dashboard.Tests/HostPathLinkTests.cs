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
using Dockyard.Hosts;

namespace Dockyard.Dashboard.Tests;

// #421: paths on this computer in a container's details, such as Compose's project folder and files, link to the folder
// in the file manager and to the real file in the editor, when they are there on this computer.
[Trait("Kind", "Unit")]
[Trait("Kind", "Ui")]
[Trait("Component", "PathLinks")]
public sealed class HostPathLinkTests
{
    const string WorkingDir = "com.docker.compose.project.working_dir";
    const string ConfigFiles = "com.docker.compose.project.config_files";

    public static TheoryData<HostOs, string, string[]> Values => new()
    {
        { HostOs.Windows, @"C:\Users\me\Downloads\dockyard-sample", [@"C:\Users\me\Downloads\dockyard-sample"] },
        { HostOs.Windows, @"C:\Users\John Doe\my app\compose.yaml,C:\Users\John Doe\my app\compose.override.yaml",
            [@"C:\Users\John Doe\my app\compose.yaml", @"C:\Users\John Doe\my app\compose.override.yaml"] },
        { HostOs.Windows, @"C:\a\x.yaml, d:\b\y.yaml", [@"C:\a\x.yaml", @"d:\b\y.yaml"] },
        { HostOs.Windows, @"C:\Program Files\app;C:\tools", [@"C:\Program Files\app", @"C:\tools"] },
        { HostOs.Windows, @"--config=C:\etc\app.yaml", [@"C:\etc\app.yaml"] },
        { HostOs.Windows, "\"C:\\Users\\me\\\"", [@"C:\Users\me"] },
        { HostOs.Windows, @"C:\", [@"C:\"] },
        { HostOs.Windows, @"C:\x\..\y", [] },
        { HostOs.Windows, @"C:\x\.\y", [] },
        { HostOs.Windows, @"C:\x\file.txt:secret", [] },
        { HostOs.Windows, "C:/Users/me", [] },
        { HostOs.Windows, @"\\server\share\x", [] },
        { HostOs.Windows, @"relative\path", [] },
        { HostOs.Windows, "/usr/bin", [] },
        { HostOs.Windows, "see C:\\x for more", [] },
        { HostOs.Linux, "/home/me/proj", ["/home/me/proj"] },
        { HostOs.Linux, "/home/me/my app/compose.yaml,/home/me/my app/override.yaml",
            ["/home/me/my app/compose.yaml,/home/me/my app/override.yaml", "/home/me/my app/compose.yaml", "/home/me/my app/override.yaml"] },
        { HostOs.MacOS, "/Users/me/proj/", ["/Users/me/proj"] },
        { HostOs.Linux, "/home/me/../etc", [] },
        { HostOs.Linux, "/", [] },
        { HostOs.Linux, @"C:\x", [] },
        { HostOs.Linux, "", [] },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void A_path_here_is_a_whole_value_or_a_whole_entry_of_a_list(HostOs host, string value, string[] paths)
    {
        var found = HostPaths.Find(value, host);
        Assert.Equal(paths, found.Select(s => s.Path));
        Assert.All(found, s => Assert.Equal(s.Path, value.Substring(s.Start, s.Length)));
    }

    [Theory]
    [InlineData(HostOs.Windows, EngineId.Linux, EndpointKind.NamedPipe, false, true, true)]
    [InlineData(HostOs.Windows, EngineId.Windows, EndpointKind.NamedPipe, true, true, false)]
    [InlineData(HostOs.Windows, null, EndpointKind.Tcp, false, true, false)]
    [InlineData(HostOs.Windows, null, EndpointKind.NamedPipe, false, true, false)]
    [InlineData(HostOs.Linux, EngineId.Linux, EndpointKind.Unix, false, true, false)]
    [InlineData(HostOs.Linux, null, EndpointKind.Tcp, false, false, false)]
    [InlineData(HostOs.MacOS, EngineId.Linux, EndpointKind.Unix, false, true, false)]
    [InlineData(HostOs.MacOS, null, EndpointKind.Tcp, false, false, false)]
    public void Which_values_can_name_paths_here(HostOs host, EngineId? engine, EndpointKind endpoint, bool windows, bool compose, bool drives) =>
        Assert.Equal(new HostPathScope(host, compose, drives), HostPathScope.For(host, engine, endpoint, windows));

    static ContainerInspect Box(Dictionary<string, string> labels, params string[] env) => new()
    {
        Id = "abc",
        Name = "/web",
        Config = new ContainerConfig { Image = "nginx", Env = [.. env], Labels = labels },
    };

    static IReadOnlyList<KeyValue> Items(InspectViewModel vm, string section) => vm.Sections.Single(s => s.Title == section).Items;

    [Fact]
    public void Windows_paths_link_to_what_they_are_here_and_container_paths_stay_the_container_s()
    {
        var box = Box(new()
        {
            [WorkingDir] = @"C:\Users\me\app",
            [ConfigFiles] = @"C:\Users\me\app\compose.yaml,C:\Users\me\app\gone.yaml",
            ["tool"] = @"C:\tools\run.cmd",
        }, @"DATA=C:\Users\me\app\data;C:\nowhere", "PATH=/usr/bin:/bin");
        var vm = new InspectViewModel(box, scope: new HostPathScope(HostOs.Windows, ComposeLabels: true, DrivePaths: true));

        Assert.Equal([@"C:\Users\me\app\data", @"C:\nowhere", @"C:\Users\me\app\compose.yaml", @"C:\Users\me\app\gone.yaml", @"C:\Users\me\app", @"C:\tools\run.cmd"], vm.PathsHere());
        Assert.DoesNotContain(vm.Paths(), p => p.Contains("Users"));

        vm.ShowPathsHere(new Dictionary<string, HostItem>
        {
            [@"C:\Users\me\app"] = HostItem.Folder,
            [@"C:\Users\me\app\compose.yaml"] = HostItem.File,
            [@"C:\Users\me\app\data"] = HostItem.Folder,
            [@"C:\tools\run.cmd"] = HostItem.Program,
        });
        vm.ShowPaths(new Dictionary<string, bool> { ["/usr/bin"] = true });

        var labels = Items(vm, "Labels");
        Assert.Equal(new ContainerLink(ContainerLinkKind.HostFolder, @"C:\Users\me\app"), labels.Single(l => l.Key == WorkingDir).Parts.Single().Link);
        var files = labels.Single(l => l.Key == ConfigFiles).Parts;
        Assert.Equal([@"C:\Users\me\app\compose.yaml", @",C:\Users\me\app\gone.yaml"], files.Select(p => p.Text));
        Assert.Equal(new ContainerLink(ContainerLinkKind.HostFile, @"C:\Users\me\app\compose.yaml"), files[0].Link);
        Assert.Equal("Open this file in your editor on this computer", files[0].Tip);
        Assert.False(files[1].IsLink);
        Assert.Equal("Open the folder this is in on this computer", labels.Single(l => l.Key == "tool").Parts.Single().Tip);

        var env = Items(vm, "Environment");
        Assert.Equal([@"C:\Users\me\app\data", @";C:\nowhere"], env.Single(e => e.Key == "DATA").Parts.Select(p => p.Text));
        Assert.Equal(new ContainerLink(ContainerLinkKind.HostFolder, @"C:\Users\me\app\data"), env.Single(e => e.Key == "DATA").Parts[0].Link);
        Assert.Equal(new ContainerLink(ContainerLinkKind.Folder, "/usr/bin"), env.Single(e => e.Key == "PATH").Parts[0].Link);
    }

    [Fact]
    public void Without_a_local_Linux_engine_only_Compose_s_labels_name_paths_here()
    {
        var box = Box(new() { [WorkingDir] = @"C:\app", ["other"] = @"C:\data" }, @"DATA=C:\data");

        var windowsEngine = new InspectViewModel(box, scope: HostPathScope.For(HostOs.Windows, EngineId.Windows, EndpointKind.NamedPipe, true));
        Assert.Equal([@"C:\app"], windowsEngine.PathsHere());

        Assert.Empty(new InspectViewModel(box).PathsHere());
        Assert.Empty(new InspectViewModel(box, scope: HostPathScope.For(HostOs.Linux, null, EndpointKind.Tcp, false)).PathsHere());
    }

    [Fact]
    public void A_whole_value_that_is_here_wins_over_the_entries_in_it()
    {
        const string value = "/home/me/a,b";
        var vm = new InspectViewModel(Box(new() { [WorkingDir] = value }), scope: new HostPathScope(HostOs.Linux, ComposeLabels: true, DrivePaths: false));
        Assert.Equal([value, "/home/me/a"], vm.PathsHere());

        vm.ShowPathsHere(new Dictionary<string, HostItem> { [value] = HostItem.Folder, ["/home/me/a"] = HostItem.Folder });

        Assert.Equal(new ContainerLink(ContainerLinkKind.HostFolder, value), Items(vm, "Labels").Single().Parts.Single().Link);
        Assert.DoesNotContain(value, vm.Paths());
    }

    [Fact]
    public async Task What_a_path_is_is_asked_of_this_computer()
    {
        var root = Directory.CreateTempSubdirectory("dockyard-here").FullName;
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, "my app")).FullName;
            var file = Path.Combine(folder, "compose.yaml");
            await File.WriteAllTextAsync(file, "services: {}\n", TestContext.Current.CancellationToken);
            var program = Path.Combine(folder, OperatingSystem.IsWindows() ? "start.cmd" : "start");
            await File.WriteAllTextAsync(program, "echo hi\n", TestContext.Current.CancellationToken);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var missing = Path.Combine(root, "gone.yaml");

            var found = await HostPaths.FindAsync(HostPaths.Stat, [folder, file, program, missing, file], TestContext.Current.CancellationToken);

            Assert.Equal(new Dictionary<string, HostItem> { [folder] = HostItem.Folder, [file] = HostItem.File, [program] = HostItem.Program }, found);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task A_check_that_fails_leaves_out_only_that_path()
    {
        var found = await HostPaths.FindAsync(p => p == "/denied" ? throw new UnauthorizedAccessException() : HostItem.Folder, ["/denied", "/home"], TestContext.Current.CancellationToken);
        Assert.Equal(new Dictionary<string, HostItem> { ["/home"] = HostItem.Folder }, found);
    }

    [Fact]
    public Task Clicking_a_path_here_opens_the_folder_or_the_real_file_without_a_copy() => HeadlessUi.Run(async () =>
    {
        var windows = OperatingSystem.IsWindows();
        var root = Directory.CreateTempSubdirectory("dockyard-compose").FullName;
        var project = Directory.CreateDirectory(Path.Combine(root, "sample app")).FullName;
        var compose = Path.Combine(project, "compose.yaml");
        var overrides = Path.Combine(project, "compose.override.yaml");
        File.WriteAllText(compose, "services: {}\n");
        File.WriteAllText(overrides, "services: {}\n");
        try
        {
            var box = Box(new() { [WorkingDir] = project, [ConfigFiles] = $"{compose},{overrides}" }, windows ? [$"SITE={project}"] : []);
            var shell = TestShell.New();
            MountLinkTests.Set(shell.Session, "client", new DockerClient(DockerEndpoint.Parse(windows ? "npipe:////./pipe/dockyard_linux" : "unix:///nonexistent.sock"), new MountLinkTests.Engine(box, false)));
            if (windows) MountLinkTests.Set(shell.Session, "contextName", EngineIds.Context(EngineId.Linux));
            var item = new ContainerItem("abc");
            item.Update(new ContainerSummary { Id = "abc", Names = ["/web"], State = "exited", Image = "nginx" });
            List<string> errors = [], infos = [], folders = [], files = [];
            var detail = new ContainerDetailViewModel(shell.Containers, shell.Session, item, errors.Add, windows ? HostOs.Windows : HostOs.Linux, infos.Add)
            {
                FolderOpener = folders.Add,
                FileOpener = files.Add,
                SelectedTab = 2,
            };
            var window = new Window { Width = 900, Height = 900, Content = new ContainerDetailView { DataContext = detail } };
            window.Show();
            try
            {
                await MountLinkTests.Until(() => detail.Inspect?.Sections.Single(s => s.Title == "Labels").Items.All(i => i.Parts.Any(p => p.IsLink)) == true);
                var labels = Items(detail.Inspect!, "Labels");
                Assert.Equal([compose, ",", overrides], labels.Single(l => l.Key == ConfigFiles).Parts.Select(p => p.Text));
                if (windows)
                {
                    await MountLinkTests.Until(() => Items(detail.Inspect!, "Environment")[0].Parts.Any(p => p.IsLink));
                    Assert.Equal(new ContainerLink(ContainerLinkKind.HostFolder, project), Items(detail.Inspect!, "Environment")[0].Parts.Single(p => p.IsLink).Link);
                }

                Dispatcher.UIThread.RunJobs();
                var texts = window.GetVisualDescendants().OfType<LinkedText>().ToList();
                var folder = texts.Single(t => ReferenceEquals(t.Parts, labels.Single(l => l.Key == WorkingDir).Parts));
                Assert.Equal(new ContainerLink(ContainerLinkKind.HostFolder, project), folder.Parts![0].Link);
                MountLinkTests.Click(window, folder, folder.Parts[0]);
                Assert.Equal([project], folders);

                var list = texts.Single(t => ReferenceEquals(t.Parts, labels.Single(l => l.Key == ConfigFiles).Parts));
                Assert.Equal(new ContainerLink(ContainerLinkKind.HostFile, overrides), list.Parts![2].Link);
                MountLinkTests.Click(window, list, list.Parts[2]);
                Assert.Equal([overrides], files);

                File.Delete(compose);
                MountLinkTests.Click(window, list, list.Parts![0]);
                Assert.Equal([overrides], files);
                Assert.Contains("is not there on this computer any more", Assert.Single(errors));
                Assert.Empty(infos);
            }
            finally
            {
                window.Close();
                detail.Dispose();
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    });
}
