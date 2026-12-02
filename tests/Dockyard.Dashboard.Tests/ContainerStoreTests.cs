using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Containers")]
public sealed class ContainerStoreTests
{
    static ContainerSummary C(string id, string name, string state = "running", string? project = null, params int[] ports) => new()
    {
        Id = id,
        Names = ["/" + name],
        Image = "img-" + name,
        State = state,
        Status = state,
        Labels = project is null ? null : new() { [ContainerItem.ProjectLabel] = project, [ContainerItem.ServiceLabel] = name },
        Ports = ports.Select(p => new PortMapping { IP = "0.0.0.0", PrivatePort = 80, PublicPort = p, Type = "tcp" })
            .Concat(ports.Select(p => new PortMapping { IP = "::", PrivatePort = 80, PublicPort = p, Type = "tcp" })).ToList(),
    };

    static List<string> Describe(IEnumerable<object> rows) => rows.Select(r => r switch
    {
        ProjectRow p => $"#{p.Name} {p.Summary}",
        ContainerItem i => i.Name,
        _ => "?",
    }).ToList();

    [Fact]
    public void Compose_projects_are_expandable_rows_before_containers_of_their_own()
    {
        var store = new ContainerStore();
        store.Reset([C("1", "redis"), C("2", "shop-db", project: "shop"), C("3", "shop-api", "exited", "shop"), C("4", "alpha-web", project: "alpha")]);

        Assert.Equal(["#alpha 1/1 running", "alpha-web", "#shop 1/2 running", "shop-api", "shop-db", "redis"], Describe(store.Rows));

        store.ToggleProject("shop");
        Assert.Equal(["#alpha 1/1 running", "alpha-web", "#shop 1/2 running", "redis"], Describe(store.Rows));
        Assert.False(store.FindProject("shop")!.IsExpanded);
    }

    [Fact]
    public void Without_projects_there_are_only_containers()
    {
        var store = new ContainerStore();
        store.Reset([C("1", "b"), C("2", "a")]);
        Assert.Equal(["a", "b"], Describe(store.Rows));
    }

    [Fact]
    public void Recent_compose_files_without_containers_show_as_projects()
    {
        var store = new ContainerStore();
        store.Reset([C("1", "redis")]);
        store.SetRecents([new RecentCompose { Path = Path.Combine("src", "blog", "compose.yaml"), Project = "blog" }]);
        Assert.Equal(["#blog not running", "redis"], Describe(store.Rows));
    }

    [Fact]
    public void Filter_matches_name_image_and_project()
    {
        var store = new ContainerStore();
        store.Reset([C("1", "redis"), C("2", "db", project: "shop")]);

        store.Filter = "SHOP";
        Assert.Equal(["#shop 1/1 running", "db"], Describe(store.Rows));

        store.Filter = "img-red";
        Assert.Equal(["redis"], Describe(store.Rows));
    }

    [Fact]
    public void Upsert_keeps_item_instance_and_remove_drops_it()
    {
        var store = new ContainerStore();
        store.Reset([C("1", "web")]);
        var item = store.Get("1");

        store.Upsert(C("1", "web", "exited"));
        Assert.Same(item, store.Get("1"));
        Assert.False(item!.IsRunning);

        store.Upsert(C("2", "new"));
        Assert.Equal(2, store.Items.Count);

        store.Remove("1");
        Assert.Null(store.Get("1"));
        Assert.Equal(["new"], Describe(store.Rows));
    }

    [Fact]
    public void Ports_are_distinct_and_formatted()
    {
        var store = new ContainerStore();
        store.Reset([C("1", "web", ports: [8443, 8080])]);
        var item = store.Get("1")!;
        Assert.Equal("8080→80/tcp  8443→80/tcp", item.PortsText);
        Assert.Equal("http://127.0.0.1:8080", item.Ports[0].Url);
    }

    [Fact]
    public void Usage_history_keeps_last_60_samples_and_clears_when_stopped()
    {
        var store = new ContainerStore();
        store.Reset([C("1", "web")]);
        var item = store.Get("1")!;
        for (var i = 0; i < 70; i++) item.ApplyUsage(new ContainerUsage(i, (ulong)i * 10, 0));

        Assert.Equal(60, item.CpuHistory.Length);
        Assert.Equal(69, item.CpuHistory[^1]);
        Assert.Equal(10, item.CpuHistory[0]);

        store.Upsert(C("1", "web", "exited"));
        Assert.False(item.HasUsage);
        Assert.Empty(item.CpuHistory);
    }

    // Docker marks a container dead while it removes it, so a read that raced the destroy event returns it as dead.
    [Fact]
    public void A_removed_container_read_back_as_dead_does_not_return()
    {
        var store = new ContainerStore();
        store.Reset([C("1", "web"), C("2", "db")]);

        store.Remove("1");
        store.Upsert(C("1", "web", "dead"));
        store.Reset([C("1", "web", "dead"), C("2", "db")]);

        Assert.Null(store.Get("1"));
        Assert.Equal(["db"], Describe(store.Rows));
    }

    [Fact]
    public void A_container_docker_reports_dead_shows_as_dead()
    {
        var store = new ContainerStore();
        store.Reset([C("1", "web", "dead")]);
        store.Upsert(C("2", "db", "dead"));

        Assert.Equal(["db", "web"], Describe(store.Rows));
    }

    [Fact]
    public void After_an_engine_switch_the_new_engine_lists_what_it_has()
    {
        var store = new ContainerStore();
        store.Reset([C("1", "web")]);
        store.Remove("1");
        store.Clear();

        store.Reset([C("1", "web")]);
        Assert.NotNull(store.Get("1"));
    }
}