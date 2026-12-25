using System.Reflection;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Clusters;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Tests;

// When each of the cluster screen's commands can run, under each condition that can stop it. One row per command, one
// column per condition: Ready (Linux engine, kind there, nothing running, a running cluster picked), Busy (a kind run in
// progress), NoKind, Windows (the Windows engine), Stopped (the picked cluster is stopped), None (nothing picked).
[Trait("Kind", "Unit")]
[Trait("Component", "Clusters")]
public sealed class ClusterCommandRuleTests
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    enum State { Ready, Busy, NoKind, Windows, Stopped, None }

    static readonly string Cluster = $"s12rule{Guid.NewGuid():N}"[..14];

    static ContainerSummary Node(string state) => new()
    {
        Id = $"{Cluster}-id",
        Names = [$"/{Cluster}-control-plane"],
        State = state,
        Image = "kindest/node:v1.36.0",
        Labels = new() { [KindClusters.ClusterLabel] = Cluster, [KindClusters.RoleLabel] = "control-plane" },
    };

    static void UseEngine(ShellViewModel shell, bool windows)
    {
        var client = new DockerClient(Dockyard.Engine.Transport.DockerEndpoint.Parse(windows ? "npipe:////./pipe/docker_engine" : "unix:///nonexistent.sock"));
        if (windows) typeof(DockerClient).GetProperty(nameof(DockerClient.OsType))!.SetValue(client, "windows");
        typeof(EngineSession).GetField("client", Any)!.SetValue(shell.Session, client);
        typeof(EngineSession).GetProperty(nameof(EngineSession.ContextName))!.SetValue(shell.Session, windows ? "win" : "linux");
        typeof(EngineSession).GetProperty(nameof(EngineSession.State))!.SetValue(shell.Session, SessionState.Unavailable);
    }

    static async Task<ClustersViewModel> In(State state)
    {
        var shell = TestShell.New();
        var clusters = shell.Clusters;
        UseEngine(shell, windows: false);
        shell.Session.Containers.Reset([Node(state == State.Stopped ? "exited" : "running")]);
        await clusters.Reload();
        typeof(ClustersViewModel).GetField("kind", Any)!.SetValue(clusters, state == State.NoKind ? null : "kind");
        clusters.Selected = state == State.None ? null : clusters.Rows.Single(r => r.Name == Cluster);
        if (state == State.Busy) typeof(ClustersViewModel).GetProperty("Busy", Any)!.SetValue(clusters, "Creating");
        if (state == State.Windows) UseEngine(shell, windows: true);
        return clusters;
    }

    static readonly State[] States = Enum.GetValues<State>();

    static string Row(params State[] enabled) => string.Join(" ", States.Select(s => enabled.Contains(s) ? "on" : "-"));

    static string Can(ClustersViewModel c, string command) =>
        typeof(ClustersViewModel).GetProperty(command)!.GetValue(c) is System.Windows.Input.ICommand cmd
            ? cmd.CanExecute(command.EndsWith("RowCommand", StringComparison.Ordinal) ? c.Rows.Single() : null) ? "on" : "-"
            : throw new InvalidOperationException(command);

    public static TheoryData<string, string> Rules => new()
    {
        // Anything that runs kind, or writes the kubeconfig or a definition a kind run also writes: the engine Linux's,
        // kind there and no kind run going on.
        { nameof(ClustersViewModel.CreateCommand), Row(State.Ready, State.Stopped, State.None) },
        { nameof(ClustersViewModel.RemakeLostCommand), Row(State.Ready, State.Stopped, State.None) },
        { nameof(ClustersViewModel.DeleteCommand), Row(State.Ready, State.Stopped) },
        { nameof(ClustersViewModel.DeleteRowCommand), Row(State.Ready, State.Stopped, State.None) },
        { nameof(ClustersViewModel.DuplicateCommand), Row(State.Ready, State.Stopped) },
        { nameof(ClustersViewModel.RecreateCommand), Row(State.Ready, State.Stopped) },
        { nameof(ClustersViewModel.UpgradeCommand), Row(State.Ready, State.Stopped) },
        { nameof(ClustersViewModel.EditCommand), Row(State.Ready) },
        { nameof(ClustersViewModel.UseContextCommand), Row(State.Ready) },
        // Docker's own start and stop, and the load balancer's settings: no kind needed, but nothing else changing.
        { nameof(ClustersViewModel.ToggleCommand), Row(State.Ready, State.NoKind, State.Stopped) },
        { nameof(ClustersViewModel.ToggleRowCommand), Row(State.Ready, State.NoKind, State.Stopped, State.None) },
        { nameof(ClustersViewModel.LoadBalancerCommand), Row(State.Ready, State.NoKind, State.Stopped) },
        { nameof(ClustersViewModel.ForgetLostCommand), Row(State.Ready, State.NoKind, State.Stopped, State.None) },
        // Reading a running cluster, also while a kind run goes on: the token through kubectl in its node, the
        // kubeconfig through kind.
        { nameof(ClustersViewModel.CopyHeadlampTokenCommand), Row(State.Ready, State.Busy, State.NoKind) },
        { nameof(ClustersViewModel.CopyKubeconfigCommand), Row(State.Ready, State.Busy) },
        // Only with Headlamp in the cluster's definition, which this one has none of.
        { nameof(ClustersViewModel.OpenHeadlampCommand), Row() },
    };

    [Theory]
    [MemberData(nameof(Rules))]
    public Task A_command_runs_only_where_its_rule_says(string command, string expected) => HeadlessUi.Run(async () =>
    {
        var actual = new List<string>();
        foreach (var state in States) actual.Add(Can(await In(state), command));
        Assert.Equal(expected, string.Join(" ", actual));
    });
}
