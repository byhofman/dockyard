namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Kind", "Architecture")]
[Trait("Component", "ReportIssue")]
public sealed class IssueReportTests
{
    [Fact]
    public void The_new_issue_fills_in_the_form_fields_by_their_ids()
    {
        var url = new Uri(IssueReport.Url("CLI", "0.12.0", "Microsoft Windows 10.0.26300 (x64)"));

        Assert.Equal("https://github.com/byhofman/dockyard/issues/new", url.GetLeftPart(UriPartial.Path));
        var query = url.Query.TrimStart('?').Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        Assert.Equal("bug.yml", query["template"]);
        Assert.Equal("CLI", query["app"]);
        Assert.Equal("0.12.0", query["version"]);
        Assert.Equal("Microsoft Windows 10.0.26300 (x64)", query["os"]);
    }

    [Fact]
    public void The_form_has_the_fields_the_apps_fill_in_and_the_where_they_name()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Dockyard.slnx"))) root = Path.GetDirectoryName(root)!;
        var form = File.ReadAllText(Path.Combine(root, ".github", "ISSUE_TEMPLATE", "bug.yml"));

        foreach (var id in new[] { "app", "version", "os" }) Assert.Contains($"id: {id}", form);
        foreach (var app in new[] { "Dashboard", "CLI" }) Assert.Contains($"- {app}", form);
    }
}
