using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Sections;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Images")]
[Trait("Component", "Volumes")]
[Trait("Component", "Networks")]
public sealed class ResourceLogicTests
{
    static ContainerItem Item(string id, string name, string state = "running", string? project = null, string? service = null,
        string imageId = "sha256:img", string? files = null, params string[] volumes)
    {
        var labels = new Dictionary<string, string>();
        if (project is not null)
        {
            labels[ContainerItem.ProjectLabel] = project;
            labels[ContainerItem.ServiceLabel] = service ?? name;
            labels[ComposeCatalog.WorkingDirLabel] = @"C:\src\" + project;
            if (files is not null) labels[ComposeCatalog.ConfigFilesLabel] = files;
        }
        var item = new ContainerItem(id);
        item.Update(new ContainerSummary
        {
            Id = id,
            Names = ["/" + name],
            State = state,
            ImageID = imageId,
            Labels = labels,
            Mounts = volumes.Select(v => new MountPoint { Type = "volume", Name = v, Destination = "/d" }).ToList(),
        });
        return item;
    }

    [Fact]
    public void Compose_projects_group_services_and_merge_recents()
    {
        var dir = Directory.CreateTempSubdirectory("dy-compose").FullName;
        var file = Path.Combine(dir, "compose.yaml");
        File.WriteAllText(file, "services: {}");
        var containers = new[]
        {
            Item("1", "shop-api-1", project: "shop", service: "api", files: file),
            Item("2", "shop-db-1", "exited", project: "shop", service: "db"),
            Item("3", "redis"),
        };
        var recents = new[]
        {
            new RecentCompose { Path = file, Project = "shop" },
            new RecentCompose { Path = @"C:\src\blog\compose.yaml", Project = "blog" },
        };

        var projects = ComposeCatalog.Build(containers, recents);

        Assert.Equal(["blog", "shop"], projects.Select(p => p.Name));
        var shop = projects[1];
        Assert.Equal(["api", "db"], shop.Services.Select(s => s.Name));
        Assert.Equal("1/2 running", shop.Summary);
        Assert.True(shop.CanUp);
        Assert.Equal("not running", projects[0].Summary);
        Assert.Equal([@"C:\src\blog\compose.yaml"], projects[0].ConfigFiles);
        Directory.Delete(dir, recursive: true);
    }

    [Theory]
    [InlineData(@"\\fabrikam.example\share\compose.yaml")]
    [InlineData("//fabrikam.example/share/compose.yaml")]
    [InlineData("compose.yaml")]
    [InlineData("/nowhere/compose.yaml")]
    public void Compose_files_from_labels_are_only_used_when_they_are_on_this_machine(string labelled)
    {
        var projects = ComposeCatalog.Build([Item("1", "x-api-1", project: "x", service: "api", files: labelled)], []);

        Assert.Empty(projects[0].ConfigFiles);
        Assert.False(projects[0].CanUp);
    }

    [Fact]
    public void Compose_cli_arguments()
    {
        var dir = Directory.CreateTempSubdirectory("dockyard-compose").FullName;
        var file = Path.Combine(dir, "compose.yaml");
        File.WriteAllText(file, "services: {}\n");
        var withFiles = new ComposeProject("shop", dir, [file], []);
        Assert.Equal(["--context", "linux", "compose", "-p", "shop", "-f", file, "--project-directory", dir, "up", "-d"],
            ComposeCli.Args("linux", withFiles, "up", "-d"));

        // Files moved or deleted since: compose still downs the project by its name.
        Directory.Delete(dir, recursive: true);
        Assert.Equal(["--context", "linux", "compose", "-p", "shop", "down", "--volumes"], ComposeCli.Args("linux", withFiles, "down", "--volumes"));

        var byName = new ComposeProject("shop", null, [], []);
        Assert.Equal(["--context", "win", "compose", "-p", "shop", "down"], ComposeCli.Args("win", byName, "down"));
        Assert.False(byName.CanUp);
    }

    [Theory]
    [InlineData("My Shop!", "compose.yaml", "myshop")]
    [InlineData("api_v2-x", "docker-compose.yml", "api_v2-x")]
    public void Default_project_name_follows_compose(string dir, string file, string expected) =>
        Assert.Equal(expected, ComposeCli.DefaultProjectName(Path.Combine(Path.GetTempPath(), dir, file)));

    [Fact]
    public void Recents_are_newest_first_deduplicated_and_capped()
    {
        var s = DashboardSettings.InMemory();
        string File(int i) => Path.Combine(Path.GetTempPath(), $"p{i}", "compose.yaml");
        for (var i = 0; i < 12; i++) s.AddRecent(File(i), $"p{i}");
        s.AddRecent(File(5), "p5");

        Assert.Equal(10, s.RecentCompose.Count);
        Assert.Equal("p5", s.RecentCompose[0].Project);
        Assert.Single(s.RecentCompose, r => r.Project == "p5");
    }

    [Fact]
    public void Image_rows_expand_tags_and_count_users()
    {
        var images = new[]
        {
            new ImageSummary { Id = "sha256:aaaaaaaaaaaaaaaa", RepoTags = ["nginx:alpine", "web:latest"], Size = 100, Created = 0 },
            new ImageSummary { Id = "sha256:bbbbbbbbbbbbbbbb", RepoTags = null, Size = 5, Created = 0 },
        };
        var containers = new[] { Item("1", "web", imageId: "sha256:aaaaaaaaaaaaaaaa"), Item("2", "web2", imageId: "sha256:aaaaaaaaaaaaaaaa") };

        var rows = ImageUsage.Rows(images, containers);

        Assert.Equal(["nginx:alpine", "web:latest", "<none>"], rows.Select(r => r.Reference));
        Assert.Equal("2 containers", rows[0].UsageText);
        Assert.True(rows[2].IsDangling);
        Assert.Equal("aaaaaaaaaaaa", rows[0].ShortId);
    }

    [Fact]
    public void Volume_rows_map_users_and_sizes()
    {
        var anon = new string('a', 64);
        var volumes = new[] { new Volume { Name = "pgdata", Driver = "local" }, new Volume { Name = anon, Driver = "local" } };
        var containers = new[] { Item("1", "db", volumes: ["pgdata"]), Item("2", "db-backup", "exited", volumes: ["pgdata"]) };

        var rows = VolumeRows.Rows(volumes, containers, new Dictionary<string, long> { ["pgdata"] = 2048 });

        Assert.Equal(["db", "db-backup"], rows[0].UsedBy);
        Assert.False(rows[0].CanRemove);
        Assert.Equal("2 KB", rows[0].SizeText);
        Assert.True(rows[1].IsAnonymous);
        Assert.Equal("aaaaaaaaaaaa…", rows[1].DisplayName);
        Assert.Equal("", rows[1].SizeText);
    }

    [Fact]
    public void Network_drivers_and_builtins()
    {
        Assert.Equal(["nat", "transparent", "l2bridge"], NetworkDrivers.For(windows: true));
        Assert.Equal("bridge", NetworkDrivers.For(windows: false)[0]);
        Assert.True(NetworkDrivers.IsBuiltIn("host"));
        Assert.False(NetworkDrivers.IsBuiltIn("shop_default"));
    }

    [Fact]
    public void Disk_summary_reclaimable_per_category()
    {
        var df = new SystemDf
        {
            Images = [new ImageSummary { Id = "used", Size = 100 }, new ImageSummary { Id = "unused", Size = 40 }],
            Containers = [new DfContainer { SizeRw = 5, State = "running" }, new DfContainer { SizeRw = 7, State = "exited" }],
            Volumes = [new Volume { UsageData = new VolumeUsage { Size = 300, RefCount = 1 } }, new Volume { UsageData = new VolumeUsage { Size = 20, RefCount = 0 } },
                new Volume { UsageData = new VolumeUsage { Size = -1, RefCount = -1 } }],
            BuildCache = [new BuildCacheRecord { Size = 900, InUse = false }, new BuildCacheRecord { Size = 100, InUse = true }],
        };

        var summary = DiskSummary.From(df, [Item("1", "web", imageId: "used")]);

        Assert.Equal([(140L, 40L), (12L, 7L), (320L, 20L), (1000L, 900L)], summary.Select(c => (c.Total, c.Reclaimable)));
    }

    // The bars compare the categories' sizes, so the largest fills its bar and the others a share of it.
    [Fact]
    public void Disk_summary_names_what_is_unused_and_measures_every_bar_against_the_largest()
    {
        var anonymous = new string('c', 64);
        var df = new SystemDf
        {
            Images = [new ImageSummary { Id = "sha256:" + new string('a', 64), RepoTags = ["<none>:<none>"], Size = 50 }, new ImageSummary { Id = "used", Size = 50 },
                new ImageSummary { Id = "tagged", RepoTags = ["contoso/web:2.4"], Size = 100 }],
            Containers = [new DfContainer { Id = "1", Names = ["/web"], State = "running" }, new DfContainer { Id = "2", Names = ["/old"], State = "exited" },
                new DfContainer { Id = "3", Names = ["/paused"], State = "paused" }],
            Volumes = [new Volume { Name = "db", UsageData = new VolumeUsage { Size = 400, RefCount = 0 } }, new Volume { Name = anonymous, UsageData = new VolumeUsage { Size = 0, RefCount = 0 } }],
        };

        var summary = DiskSummary.From(df, [Item("1", "web", imageId: "used")]).ToDictionary(c => c.Name);

        Assert.Equal(["aaaaaaaaaaaa", "contoso/web:2.4"], summary["Images"].Unused);
        Assert.Equal(["old"], summary["Containers"].Unused);
        Assert.Equal(["db", "cccccccccccc…"], summary["Volumes"].Unused);
        Assert.Equal(1.0, summary["Volumes"].Share);
        Assert.Equal(0.5, summary["Images"].Share);
        Assert.Equal(0.375, summary["Images"].ReclaimableShare);
        Assert.False(summary["Build cache"].CanRemove);
    }

    [Fact]
    public void Every_remove_unused_confirm_says_what_goes_and_whether_it_comes_back()
    {
        var images = new DiskCategory(DiskKind.Images, 300, 150, 3, ["contoso/web:2.4", "fabrikam/api:1.0"]);
        var volumes = new DiskCategory(DiskKind.Volumes, 400, 400, 1, ["db"]);
        var (imagesTitle, imagesText) = DiskViewModel.Confirm(images);
        var (_, volumesText) = DiskViewModel.Confirm(volumes);

        Assert.Equal("Remove all unused images?", imagesTitle);
        Assert.Contains("2 images no container uses, tagged ones too: contoso/web:2.4, fabrikam/api:1.0.", imagesText);
        Assert.Contains("1 volume no container uses: db. Their data is deleted and cannot be recovered.", volumesText);
        Assert.Contains("cannot be recovered", DiskViewModel.ConfirmAll([images, volumes]));

        Assert.Equal("a, b, c, d, e and 2 more", SectionViewModel.Names(["a", "b", "c", "d", "e", "f", "g"]));
        var untagged = ImagesViewModel.UntaggedMessage([new ImageRow("sha256:" + new string('b', 64), "<none>", 1024, DateTimeOffset.UnixEpoch, [], [])]);
        Assert.Equal("Removes 1 image without a tag that no container uses (bbbbbbbbbbbb), 1 KB. Tagged images stay.", untagged);
        Assert.Equal("Removes 1 network no container uses: shop_default. Docker's own networks stay.",
            NetworksViewModel.UnusedMessage([new NetworkRow("n1", "shop_default", "bridge", "", 0)]));
    }
}
