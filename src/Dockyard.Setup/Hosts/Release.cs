using Dockyard.Core;

namespace Dockyard.Hosts;

sealed record Release(SemVer Version, string Tag, string? DownloadUrl);
