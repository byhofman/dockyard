using Avalonia.Headless;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Shell;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "ReportIssue")]
public sealed class ReportIssueTests
{
    [Fact]
    public async Task Report_an_issue_opens_the_form_with_the_dashboard_and_its_version()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ReportIssueTests).Assembly);
        await session.Dispatch(() =>
        {
            List<string> opened = [];
            var shell = new ShellViewModel(new RecordingSetup(), TestShell.Tools(), TestShell.Registries()) { UrlOpener = opened.Add };

            shell.ReportIssueCommand.Execute(null);

            var url = Assert.Single(opened);
            Assert.Contains("app=Dashboard", url);
            Assert.Contains($"version={Uri.EscapeDataString(ShellViewModel.Version.TrimStart('v'))}", url);
        }, CancellationToken.None);
    }
}
