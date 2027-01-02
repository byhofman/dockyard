namespace Dockyard.Core;

// A version of a tool the user chose, from where the pinned one comes, checked against the checksum its publisher puts next to
// it. The versions Dockyard brings by itself never come this way: theirs are reviewed into the repository.
static class PublishedVersions
{
    public static bool Has(CliTool tool) => tool.Id is Component.Compose or Component.Buildx or Component.Kind or Component.Kubectl or Component.Helm;

    public static Release Of(Release pin, SemVer version) => new(version, $"v{version}", pin.DownloadUrl!.Replace($"v{pin.Version}", $"v{version}", StringComparison.Ordinal));

    public static string ChecksumUrl(CliTool tool, string url) => tool.Id switch
    {
        Component.Compose or Component.Kubectl => url + ".sha256",
        Component.Buildx => url[..(url.LastIndexOf('/') + 1)] + "checksums.txt",
        Component.Kind or Component.Helm => url + ".sha256sum",
        _ => throw new ArgumentException($"{tool.Title}'s publisher has no checksums"),
    };
}
