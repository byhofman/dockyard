using Avalonia.Headless;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Kind;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Clusters")]
[Trait("Component", "Images")]
public sealed class KindLoadTests
{
    [Fact]
    public void Kind_loads_the_images_into_the_named_cluster() =>
        Assert.Equal(["load", "docker-image", "--name", "dev", "myapp:1.0", "api:2"], KindCli.Load("dev", ["myapp:1.0", "api:2"]));

    [Theory]
    [InlineData("myapp", true)]
    [InlineData("myapp:latest", true)]
    [InlineData("localhost:5000/myapp", true)]
    [InlineData("localhost:5000/myapp:1.0", false)]
    [InlineData("myapp:1.0", false)]
    [InlineData("myapp@sha256:abc", false)]
    public void Only_an_image_tagged_latest_or_not_at_all_gets_the_pull_policy_note(string image, bool noted) =>
        Assert.Equal(noted, KindActions.PullPolicyNote([image]) is not null);

    [Fact]
    public void The_note_names_the_latest_images_and_what_to_do()
    {
        var note = KindActions.PullPolicyNote(["web", "api:1.0", "db:latest"])!;

        Assert.StartsWith("web, db:latest are tagged latest", note);
        Assert.Contains("imagePullPolicy: IfNotPresent", note);
        Assert.Null(KindActions.PullPolicyNote(["api:1.0"]));
    }

    static ContainerSummary Node(string cluster, string role, string state) => new()
    {
        Id = $"{cluster}-{role}-id",
        Names = [$"/{cluster}-{role}"],
        State = state,
        Image = "kindest/node:v1.37.0",
        Labels = new() { [KindClusters.ClusterLabel] = cluster, [KindClusters.RoleLabel] = role },
    };

    [Fact]
    public async Task Images_offer_a_cluster_load_only_while_a_kind_cluster_runs()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(KindLoadTests).Assembly);
        await session.Dispatch(() =>
        {
            var shell = TestShell.New();
            var images = (ImagesViewModel)shell.Sections.Single(s => s.Title == "Images").Content;
            shell.Session.Containers.Reset([Node("stopped", "control-plane", "exited")]);
            Assert.False(images.CanLoadIntoCluster);

            shell.Session.Containers.Reset([Node("stopped", "control-plane", "exited"), Node("dev", "control-plane", "running"), Node("dev", "worker", "running")]);
            Assert.True(images.CanLoadIntoCluster);
            Assert.Equal(["dev"], shell.Clusters.RunningClusters);
        }, TestContext.Current.CancellationToken);
    }
}
