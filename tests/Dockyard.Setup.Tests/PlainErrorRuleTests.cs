using System.Text.RegularExpressions;

namespace Dockyard.Setup.Tests;

// #286: what the dashboard, the tray, setup and the CLI show is said in words (ErrorLog.Explain, Failures.Explain), never an
// exception's own text, and no build turns .NET's texts into resource keys.
[Trait("Kind", "Architecture")]
[Trait("Component", "Failures")]
public sealed partial class PlainErrorRuleTests
{
    static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Dockyard.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    // Where an exception's own text is the words: Dockyard's own ArgumentException for wrong arguments, an endpoint
    // DockerEndpoint names, and a compose file's YAML problem with its line.
    static readonly string[] Allowed =
    [
        "Dockyard.Cli/Commands.cs: error = e.Message;",
        "Dockyard.Cli/Commands.cs: env.Error.WriteLine(e.Message);",
        "Dockyard.Dashboard/Headless.cs: error = e.Message;",
        "Dockyard.Dashboard/Headless.cs: launch.Error.WriteLine(e.Message);",
        "Dockyard.Dashboard/Store/EngineSession.cs: Error = ex is FormatException ? ex.Message : Failures.Text(ex);",
        "Dockyard.Dashboard/Features/Containers/ComposeFile.cs: return ((int)e.Start.Line, e.Message.Split(\". \")[0].TrimEnd('.'));",
    ];

    [GeneratedRegex(@"\b(e|ex)\.Message\b")]
    private static partial Regex RawMessage();

    [Fact]
    public void The_dashboard_the_tray_and_the_cli_show_no_exception_text_of_their_own()
    {
        var src = Path.Combine(Root(), "src");
        var found = new[] { "Dockyard.Dashboard", "Dockyard.Tray", "Dockyard.Cli" }
            .SelectMany(p => Directory.GetFiles(Path.Combine(src, p), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .SelectMany(f => File.ReadAllLines(f).Where(l => RawMessage().IsMatch(l))
                .Select(l => $"{Path.GetRelativePath(src, f).Replace('\\', '/')}: {l.Trim()}"))
            .Except(Allowed)
            .ToList();
        Assert.True(found.Count == 0, string.Join("\n", found));
    }

    [Fact]
    public void No_project_replaces_dotnets_error_texts_with_resource_keys()
    {
        var projects = Directory.GetFiles(Path.Combine(Root(), "src"), "*.csproj", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains("UseSystemResourceKeys", StringComparison.Ordinal))
            .Select(Path.GetFileName);
        Assert.Empty(projects);
    }
}
