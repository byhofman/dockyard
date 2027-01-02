namespace Dockyard.Core;

sealed record Release(SemVer Version, string Tag, string? DownloadUrl)
{
    // The lowest version of Dockyard's other parts it works with, by the name components.json gives them.
    public IReadOnlyDictionary<string, SemVer>? Requires { get; init; }
}
