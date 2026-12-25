using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia.Headless;
using Avalonia.Threading;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Builds;
using Dockyard.Dashboard.Features.Clusters;
using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Parts.Terminals;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Tests.Shared;

namespace Dockyard.Dashboard.Tests;

// Every docker, kind and kubectl call reaches the engine the dashboard shows: the session's context, or default while
// none resolved, decided once in DockerContext.ForCli.
[Trait("Kind", "Unit")]
[Trait("Kind", "Architecture")]
[Trait("Kind", "Integration")]
[Trait("Component", "CliContext")]
public sealed class CliContextTests
{
    const string Missing = "dockyard-test-s11-no-such-context";

    static Task Ui(Func<Task> test) => HeadlessUi.Run(test);

    static ShellViewModel Shell(string context)
    {
        var shell = TestShell.New();
        typeof(EngineSession).GetProperty(nameof(EngineSession.ContextName))!.SetValue(shell.Session, context);
        return shell;
    }

    static T Section<T>(ShellViewModel shell) => shell.Sections.Select(s => s.Content).OfType<T>().Single();

    static Task Invoke(object target, string method, params object?[] args) =>
        (Task)target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args)!;

    static void Set(object target, string field, object? value) =>
        target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5);
        }
        Dispatcher.UIThread.RunJobs();
    }

    static ContainerItem Running(string id)
    {
        var item = new ContainerItem(id);
        item.Update(new ContainerSummary { Id = id, Names = ["/" + id], State = "running", Image = "alpine" });
        return item;
    }

    [Theory]
    [InlineData(null, "default")]
    [InlineData("", "default")]
    [InlineData("linux", "linux")]
    [InlineData("default", "default")]
    public void The_cli_gets_the_context_named_or_default(string? name, string context) => Assert.Equal(context, DockerContext.ForCli(name));

    [Fact]
    public Task The_session_gives_the_cli_its_context_and_default_before_one_resolved() => Ui(() =>
    {
        Assert.Equal("default", Shell("").Session.CliContext);
        Assert.Equal("linux", Shell("linux").Session.CliContext);
        return Task.CompletedTask;
    });

    [Fact]
    public void Kind_and_kubectl_get_the_same_context_as_the_other_calls()
    {
        Assert.Equal("default", KindCli.Environment("", "docker", "")["DOCKER_CONTEXT"]);
        Assert.Equal("linux", KindCli.Environment("linux", "docker", "")["DOCKER_CONTEXT"]);
        Assert.Equal("default", new ClusterShell("", "dev").Context);
        Assert.Equal(["--context", "default", "exec", "dev-control-plane", "sh", "-c"], new ClusterShell("", "dev").ApplyArgs("x")[..6]);
    }

    static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Dockyard.slnx"))) root = Path.GetDirectoryName(root)!;
        return root;
    }

    static IEnumerable<(string Path, string Text)> Sources(params string[] projects)
    {
        var root = Root();
        var sep = Path.DirectorySeparatorChar;
        return projects
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(root, "src", p), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}bin{sep}"))
            .Select(f => (Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f)));
    }

    [Fact]
    public void Only_the_session_turns_its_context_into_the_cli_s()
    {
        var reading = Sources("Dockyard.Dashboard")
            .Where(s => s.Path != "src/Dockyard.Dashboard/Store/EngineSession.cs")
            .Where(s => Regex.IsMatch(s.Text.Replace("nameof(EngineSession.ContextName)", ""), @"\bContextName\b"))
            .Select(s => s.Path).ToList();
        Assert.Empty(reading);
    }

    [Fact]
    public void Nothing_else_falls_back_to_the_default_context_by_hand()
    {
        var copies = Sources("Dockyard.Dashboard", "Dockyard.Kind", "Dockyard.Cli", "Dockyard.Engine")
            .Where(s => Regex.IsMatch(s.Text, @"Length > 0 \? \w+ : ""default"""))
            .Select(s => s.Path).ToList();
        Assert.Empty(copies);
    }

    [Fact]
    public void Only_the_cluster_shell_knows_the_control_plane_and_its_admin_config()
    {
        var spelled = Sources("Dockyard.Dashboard", "Dockyard.Kind", "Dockyard.Cli", "Dockyard.Setup")
            .Where(s => s.Path != "src/Dockyard.Kind/ClusterShell.cs")
            .Where(s => s.Text.Contains("-control-plane\"") || s.Text.Contains("AdminConfig") || s.Text.Contains("admin.conf"))
            .Select(s => s.Path).ToList();
        Assert.Empty(spelled);
    }

    // A compose that writes down what it was asked and says the context it got does not exist.
    static (ContainersViewModel Containers, List<IReadOnlyList<string>> Calls) RecordingCompose(ShellViewModel shell)
    {
        List<IReadOnlyList<string>> calls = [];
        var containers = TestSections.Containers(shell, shell.Session, (args, onLine, _) =>
        {
            calls.Add(args);
            onLine($"context \"{args[1]}\" does not exist");
            return Task.FromResult(1);
        });
        return (containers, calls);
    }

    [Fact]
    public Task Builds_list_the_history_of_the_session_s_context() => Ui(async () =>
    {
        var shell = Shell(Missing);
        typeof(EngineSession).GetProperty(nameof(EngineSession.State))!.SetValue(shell.Session, SessionState.Connected);
        var builds = Section<BuildsViewModel>(shell);
        List<IReadOnlyList<string>> calls = [];
        builds.Docker = args => { calls.Add(args); return Task.FromResult((0, "", "")); };
        await builds.Reload();
        Assert.NotEmpty(calls);
        Assert.All(calls, c => Assert.Equal(["--context", Missing], c.Take(2)));
    });

    [Fact]
    public Task Compose_commands_of_a_project_run_on_the_session_s_context() => Ui(async () =>
    {
        var shell = Shell(Missing);
        var (containers, calls) = RecordingCompose(shell);
        List<string> errors = [];
        var detail = new ComposeDetailViewModel(containers, shell.Session, new ComposeProject("s11", null, [], []), errors.Add, shell.Tools);
        await Invoke(detail, "Cli", "Stopping", new[] { "stop" });
        Assert.Equal(["--context", Missing, "compose", "-p", "s11", "stop"], Assert.Single(calls));
        Assert.Contains(Missing, Assert.Single(errors));
    });

    [Fact]
    public Task The_compose_file_is_checked_on_the_session_s_context() => Ui(async () =>
    {
        var dir = Directory.CreateTempSubdirectory("dockyard-s11-compose-").FullName;
        try
        {
            var file = Path.Combine(dir, "compose.yaml");
            await File.WriteAllTextAsync(file, "services:\n  web:\n    image: alpine\n");
            var shell = Shell(Missing);
            var detail = new ComposeDetailViewModel(Section<ContainersViewModel>(shell), shell.Session, new ComposeProject("s11", dir, [file], []), _ => { }, shell.Tools);
            List<IReadOnlyList<string>> calls = [];
            detail.CheckDelay = TimeSpan.Zero;
            detail.ComposeConfig = (args, _, _, _) => { calls.Add(args); return Task.FromResult((0, "")); };
            detail.SelectedTab = 1;
            await Until(() => detail.FileStatus == "docker compose accepts this file");
            Assert.Equal("docker compose accepts this file", detail.FileStatus);
            Assert.Equal(ComposeFile.ConfigArgs(Missing, detail.Project, file), Assert.Single(calls));
        }
        finally { Directory.Delete(dir, recursive: true); }
    });

    [Fact]
    public Task Compose_down_runs_on_the_session_s_context() => Ui(async () =>
    {
        var shell = Shell(Missing);
        var (containers, calls) = RecordingCompose(shell);
        var dialog = new Dialog("Remove", "", "Remove", _ => Task.CompletedTask);
        var e = await Assert.ThrowsAsync<ComposeFailedException>(() => containers.Compose.Down(new ComposeProject("s11", null, [], []), dialog));
        Assert.Equal(["--context", Missing], Assert.Single(calls).Take(2));
        Assert.Contains(Missing, e.Message + dialog.Progress);
    });

    [Theory]
    [InlineData("", "default")]
    [InlineData("linux", "linux")]
    public Task A_container_s_terminal_and_file_listing_use_the_session_s_context(string name, string context) => Ui(() =>
    {
        var shell = Shell(name);
        var containers = Section<ContainersViewModel>(shell);
        var item = Running("abc");
        var exec = containers.ExecTerminal(item, TerminalApp.WindowsConsole);
        Assert.Equal(["--context", context, "exec", "-it", "abc"], exec.Args.Take(5));
        var detail = new ContainerDetailViewModel(containers, shell.Session, item, _ => { });
        Assert.Equal(["--context", context, "exec", "abc"], detail.ListingArgs("/").Take(4));
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("", "default")]
    [InlineData("linux", "linux")]
    public Task An_image_s_terminal_and_scan_use_the_session_s_context(string name, string context) => Ui(async () =>
    {
        var shell = Shell(name);
        var images = Section<ImagesViewModel>(shell);
        var terminal = images.ImageTerminalCommand("abc", "redis:7", new TerminalApp(TerminalKind.Linux, "/usr/bin/xterm"));
        Assert.Contains(context, terminal.Args.SkipWhile(a => a != "dockyard-terminal").Skip(2).Take(1));

        List<IReadOnlyList<string>> calls = [];
        images.Docker = args => { calls.Add(args); return Task.FromResult((1, "", "no")); };
        await Invoke(images, "ScanImage", new ImageRow("sha256:" + new string('a', 64), "redis:7", 1000, DateTimeOffset.UnixEpoch, ["redis:7"], []));
        Assert.NotEmpty(calls);
        Assert.All(calls, c => Assert.Equal(["--context", context], c.Take(2)));
    });

    [OptInFact(OptIn.RealCli)]
    public Task A_cluster_s_volumes_and_headlamp_token_are_read_on_the_session_s_context() => Ui(async () =>
    {
        var shell = Shell(Missing);
        var cluster = new KindCluster("s11", [new KindNode("s11-control-plane", "control-plane", "running")], "v1.33.1", 6443);
        var detail = new ClusterDetail(shell.Clusters, cluster, shell.Session, shell.Logs, () => { });
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => detail.ReadVolumes());
        Assert.Contains(Missing, e.Message);

        shell.Clusters.CopyText = _ => Task.CompletedTask;
        shell.Clusters.Selected = cluster;
        await Invoke(shell.Clusters, "CopyHeadlampToken");
        Assert.Contains(shell.Notices.Toasts, t => t.IsError && t.Message.Contains(Missing));
    });

    // A kind that says which DOCKER_CONTEXT it was given, and fails.
    static string FakeKind(string dir)
    {
        if (OperatingSystem.IsWindows())
        {
            var cmd = Path.Combine(dir, "kind.cmd");
            File.WriteAllText(cmd, "@echo context=%DOCKER_CONTEXT% 1>&2\r\n@exit /b 1\r\n");
            return cmd;
        }
        var sh = Path.Combine(dir, "kind");
        File.WriteAllText(sh, "#!/bin/sh\necho \"context=$DOCKER_CONTEXT\" >&2\nexit 1\n");
        File.SetUnixFileMode(sh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return sh;
    }

    [Theory]
    [InlineData("", "default")]
    [InlineData("linux", "linux")]
    public Task Kind_runs_on_the_session_s_context(string name, string context) => Ui(async () =>
    {
        var dir = Directory.CreateTempSubdirectory("dockyard-s11-kind-").FullName;
        try
        {
            var shell = Shell(name);
            Set(shell.Clusters, "kind", FakeKind(dir));
            shell.Clusters.CopyText = _ => Task.CompletedTask;
            shell.Clusters.Selected = new KindCluster("s11", [new KindNode("s11-control-plane", "control-plane", "running")], "v1.33.1", 6443);
            await Invoke(shell.Clusters, "CopyKubeconfig");
            Assert.Contains(shell.Notices.Toasts, t => t.IsError && t.Message == $"context={context}");
        }
        finally { Directory.Delete(dir, recursive: true); }
    });
}
