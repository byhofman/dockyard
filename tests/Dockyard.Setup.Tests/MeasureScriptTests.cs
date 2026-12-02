using Dockyard.Core;
using System.Text.RegularExpressions;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Architecture")]
[Trait("Component", "Scripts")]
public sealed class MeasureScriptTests
{
    [Fact]
    public void The_budget_script_looks_for_the_processes_setup_installs()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Dockyard.slnx"))) root = Path.GetDirectoryName(root)!;
        var script = File.ReadAllText(Path.Combine(root, "scripts", "measure.ps1"));

        var names = Regex.Matches(script, @"Get-Process\s+([\w-]+)").Select(m => m.Groups[1].Value).Distinct().Order().ToArray();

        Assert.Equal(new[] { Paths.DashboardProcess, Paths.AppProcess }.Order().ToArray(), names);
    }
}
