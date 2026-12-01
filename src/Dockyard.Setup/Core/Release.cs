
namespace Dockyard.Core;

sealed record Release(SemVer Version, string Tag, string? DownloadUrl);
