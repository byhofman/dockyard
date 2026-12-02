using Dockyard.Tests.Shared;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Integration")]
[Trait("Kind", "Architecture")]
[Trait("Component", "CliContext")]
public sealed class CliProcessTests
{
    // The system shell, so the runner is checked on a process every machine has.
    static (string Exe, string[] Args) Shell(string windows, string unix) =>
        OperatingSystem.IsWindows() ? ("cmd.exe", ["/c", windows]) : ("/bin/sh", ["-c", unix]);

    [Fact]
    public async Task A_command_s_output_comes_back_whole_and_line_by_line()
    {
        var (exe, args) = Shell("echo one& echo two", "echo one; echo two");
        List<string> lines = [];
        var (exit, output, _) = await CliProcess.Run(exe, args, onOutputLine: lines.Add);
        Assert.Equal(0, exit);
        Assert.Equal(["one", "two"], lines.Select(l => l.TrimEnd()));
        Assert.Equal(["one", "two"], output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd()));
    }

    [Fact]
    public async Task A_failed_command_gives_its_exit_code_and_its_error_line_by_line()
    {
        var (exe, args) = Shell("echo no such context 1>&2& exit /b 3", "echo no such context >&2; exit 3");
        List<string> lines = [];
        var (exit, _, error) = await CliProcess.Run(exe, args, onErrorLine: lines.Add);
        Assert.Equal(3, exit);
        Assert.Contains("no such context", error);
        Assert.Contains(lines, l => l.Contains("no such context"));
    }

    [OptInFact(OptIn.RealCli)]
    public async Task The_docker_runner_fails_with_what_it_was_doing_and_dockers_error()
    {
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => DockerCommand.Output("list the nodes of dev", ["--context", "dockyard-test-no-such-context", "ps"]));
        Assert.StartsWith("Could not list the nodes of dev: ", e.Message);
    }

    // One way to run docker, kind and helm for clusters and the CLI, so a fix to how a process runs is made once.
    [Fact]
    public void Kind_and_the_CLI_start_commands_only_through_the_one_runner()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Dockyard.slnx"))) root = Path.GetDirectoryName(root)!;
        var starting = new[] { "Dockyard.Kind", "Dockyard.Cli" }
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(root, "src", p), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => File.ReadAllText(f).Contains("RedirectStandardOutput"))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .ToList();
        Assert.Equal(["src/Dockyard.Kind/CliProcess.cs"], starting);
    }
}
