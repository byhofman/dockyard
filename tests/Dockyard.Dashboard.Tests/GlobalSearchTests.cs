using Avalonia.Headless;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Sections;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "GlobalSearch")]
public sealed class GlobalSearchTests
{
    sealed class Fake(params SearchResult[] results) : ISearchable
    {
        public object? Revealed { get; private set; }
        public void ApplySearch(string text) { }
        public IEnumerable<SearchResult> Find(string text) => results.Where(r => r.Title.Contains(text, StringComparison.OrdinalIgnoreCase));
        public void Reveal(object row) => Revealed = row;
    }

    static SearchResult R(string title, string? kind = null) => new(title, "", title, kind);

    static Task Ui(Action test) =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(GlobalSearchTests).Assembly).Dispatch(test, TestContext.Current.CancellationToken);

    [Fact]
    public Task Matches_from_every_section_come_grouped_in_the_sidebars_order_with_a_few_of_each() => Ui(() =>
    {
        var sections = new[]
        {
            new Section(SectionId.Containers, "Containers", new Fake(R("web-1"), R("web-2"), R("web-3"), R("web-4"), R("web-5"), R("web-6"), R("web", "Compose projects")), null),
            new Section(SectionId.Images, "Images", new Fake(R("nginx"), R("webapp:latest")), null),
            new Section(SectionId.Disk, "Disk", new object(), null),
        };

        var hits = SearchHit.From(" web ", sections);

        Assert.Equal(["CONTAINERS", "web-1", "web-2", "web-3", "web-4", "web-5", "COMPOSE PROJECTS", "web", "IMAGES", "webapp:latest"],
            hits.Select(h => h.IsHeader ? h.HeaderText : h.Title));
        Assert.Equal("5 of 6", hits[0].TotalText);
        Assert.Equal("1", hits[^2].TotalText);
        Assert.Empty(SearchHit.From("  ", sections));
    });

    [Fact]
    public Task The_keys_move_over_the_headers_and_wrap() => Ui(() =>
    {
        var shell = TestShell.New();
        var section = new Section(SectionId.Images, "Images", new Fake(), null);
        shell.Hits.Add(new SearchHit("Images", "", "", null, null, null, IsHeader: true, Total: 2));
        shell.Hits.Add(new SearchHit("Images", "a", "", section, "a", null));
        shell.Hits.Add(new SearchHit("Volumes", "", "", null, null, null, IsHeader: true, Total: 1));
        shell.Hits.Add(new SearchHit("Volumes", "b", "", section, "b", null));
        shell.HitIndex = 1;

        shell.MoveHit(1);
        Assert.Equal(3, shell.HitIndex);
        shell.MoveHit(1);
        Assert.Equal(1, shell.HitIndex);
        shell.MoveHit(-1);
        Assert.Equal(3, shell.HitIndex);
    });

    [Fact]
    public Task Opening_a_result_clears_the_search_shows_its_section_and_picks_it() => Ui(() =>
    {
        var shell = TestShell.New();
        var images = new Fake(R("nginx"));
        var section = new Section(SectionId.Images, "Images", images, null);

        shell.Search = "ngi";
        Assert.True(shell.IsSearchOpen);
        shell.OpenHit(new SearchHit("Images", "nginx", "", section, "nginx", null));

        Assert.Same(section, shell.CurrentSection);
        Assert.Equal("", shell.Search);
        Assert.False(shell.IsSearchOpen);
        Assert.Equal("nginx", images.Revealed);
    });

    static ContainerSummary C(string id, string name, string? project = null) => new()
    {
        Id = id,
        Names = ["/" + name],
        Image = "img-" + name,
        State = "running",
        Status = "running",
        Labels = project is null ? null : new() { [ContainerItem.ProjectLabel] = project, [ContainerItem.ServiceLabel] = name },
    };

    [Fact]
    public Task A_container_in_a_folded_project_is_found_and_unfolded_when_opened() => Ui(() =>
    {
        var shell = TestShell.New();
        var containers = shell.Containers;
        containers.Store.Reset([C("1", "redis"), C("2", "shop-db", "shop"), C("3", "shop-api", "shop")]);
        containers.Store.ToggleProject("shop");
        ISearchable searchable = containers;

        var found = searchable.Find("api").ToList();
        Assert.Equal(["shop-api"], found.Select(f => f.Title));

        searchable.Reveal(found[0].Row);
        Assert.Equal("shop-api", containers.Selected?.Name);
        Assert.Contains(containers.Store.Rows, r => r is ContainerItem { Name: "shop-api" });
    });

    static ContainerSummary Node(string id, string cluster, string role) => new()
    {
        Id = id,
        Names = [$"/{cluster}-{role}"],
        Image = "kindest/node:v1.34.0",
        State = "running",
        Status = "running",
        Labels = new() { [KindClusters.ClusterLabel] = cluster, [KindClusters.RoleLabel] = role },
    };

    // #413: a kind cluster is a result of its own, above its containers, and opening it opens the cluster.
    [Fact]
    public Task A_kind_cluster_is_found_by_its_name_above_its_containers_and_opens_the_cluster() => HeadlessUi.Run(() =>
    {
        var shell = TestShell.New();
        var containers = shell.Containers;
        containers.Store.Reset([C("1", "ckad-notes"), Node("2", "ckad", "control-plane"), Node("3", "ckad", "worker"), Node("4", "prod", "control-plane"), C("5", "redis")]);

        shell.Search = "ckad";
        Assert.Equal(["CLUSTERS", "ckad", "CONTAINERS", "ckad-control-plane", "ckad-worker", "ckad-notes"],
            shell.Hits.Select(h => h.IsHeader ? h.HeaderText : h.Title));
        var hit = shell.Hits[1];
        Assert.Same(shell.Sections.Single(s => s.Id == SectionId.Containers), hit.Section);
        Assert.Equal(1, shell.HitIndex);
        Assert.NotNull(hit.Icon);

        shell.CurrentSection = shell.Sections.Single(s => s.Id == SectionId.Images);
        shell.OpenHit();

        Assert.Equal(SectionId.Containers, shell.CurrentSection.Id);
        Assert.Equal("ckad", Assert.IsType<ClusterRow>(containers.SelectedRow).Name);
        Assert.Equal("ckad", Assert.IsAssignableFrom<IClusterDetail>(containers.Detail).Name);

        shell.Search = "prod";
        Assert.Equal(["CLUSTERS", "prod", "CONTAINERS", "prod-control-plane"], shell.Hits.Select(h => h.IsHeader ? h.HeaderText : h.Title));
        shell.Search = "worker";
        Assert.DoesNotContain(shell.Hits, h => h.Kind == "Clusters");
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_container_in_a_folded_cluster_is_unfolded_when_opened() => HeadlessUi.Run(() =>
    {
        var shell = TestShell.New();
        var containers = shell.Containers;
        containers.Store.Reset([Node("2", "ckad", "control-plane"), Node("3", "ckad", "worker")]);
        containers.Store.ToggleProject(ClusterRow.KeyPrefix + "ckad");
        Assert.DoesNotContain(containers.Store.Rows, r => r is ContainerItem);
        ISearchable searchable = containers;

        searchable.Reveal(searchable.Find("worker").Single().Row);

        Assert.Equal("ckad-worker", containers.Selected?.Name);
        Assert.Contains(containers.Store.Rows, r => r is ContainerItem { Name: "ckad-worker" });
        return Task.CompletedTask;
    });
}
