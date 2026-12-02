namespace Dockyard.Cli.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Cli")]
[Trait("Component", "ReportIssue")]
public sealed class IssueCommandTests
{
    [Fact]
    public void Issue_opens_the_form_in_the_browser_where_there_is_a_desktop()
    {
        List<string> opened = [];
        using var h = new CliHarness { HasDesktop = true };

        Assert.Equal(0, Commands.Execute(["issue"], h.Environment with { Browser = url => { opened.Add(url); return true; } }));

        var url = Assert.Single(opened);
        Assert.Contains("template=bug.yml&app=CLI&version=", url);
        Assert.Contains($"Opened in your browser: {url}", h.Output);
    }

    [Fact]
    public void Issue_without_a_desktop_prints_the_address_only()
    {
        List<string> opened = [];
        using var h = new CliHarness { HasDesktop = false };

        Assert.Equal(0, Commands.Execute(["issue"], h.Environment with { Browser = url => { opened.Add(url); return true; } }));

        Assert.Empty(opened);
        Assert.StartsWith("https://github.com/byhofman/dockyard/issues/new?", h.Output.Trim());
    }
}
