namespace Dockyard.Dashboard.Tests;

public sealed class CliProcessTests
{
    static string? Docker() => CliLocator.Locate("docker");

    [Fact]
    public async Task A_command_s_output_comes_back_whole_and_line_by_line()
    {
        if (Docker() is not { } docker) { Assert.Skip("No docker CLI"); return; }
        List<string> lines = [];
        var (exit, output, _) = await CliProcess.Run(docker, ["--version"], onOutputLine: lines.Add);
        Assert.Equal(0, exit);
        Assert.StartsWith("Docker version", output);
        Assert.Equal(output.TrimEnd('\n'), string.Join('\n', lines));
    }

    [Fact]
    public async Task A_failed_command_gives_its_exit_code_and_its_error_line_by_line()
    {
        if (Docker() is not { } docker) { Assert.Skip("No docker CLI"); return; }
        List<string> lines = [];
        var (exit, _, error) = await CliProcess.Run(docker, ["--context", "dockyard-test-no-such-context", "ps"], onErrorLine: lines.Add);
        Assert.NotEqual(0, exit);
        Assert.Contains("dockyard-test-no-such-context", error);
        Assert.Contains(lines, l => l.Contains("dockyard-test-no-such-context"));
    }

    [Fact]
    public async Task The_docker_runner_fails_with_what_it_was_doing_and_dockers_error()
    {
        if (Docker() is null) { Assert.Skip("No docker CLI"); return; }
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
