using System.Runtime.InteropServices;

namespace Dockyard.Setup;

// A new issue on GitHub from the form in .github/ISSUE_TEMPLATE/bug.yml, with what the app knows filled in: the form's
// fields take their values from the query string by their ids.
public static class IssueReport
{
    public const string NewIssue = "https://github.com/" + Dockyard.Core.Paths.Repo + "/issues/new";

    public static string Os => $"{RuntimeInformation.OSDescription.Trim()} ({RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()})";

    public static string Url(string app, string version) => Url(app, version, Os);

    public static string Url(string app, string version, string os) =>
        $"{NewIssue}?template=bug.yml&app={Uri.EscapeDataString(app)}&version={Uri.EscapeDataString(version)}&os={Uri.EscapeDataString(os)}";
}
