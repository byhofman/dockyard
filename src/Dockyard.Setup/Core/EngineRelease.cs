namespace Dockyard.Core;

// Which engine release (engine/v…) an engine has: the VERSION line of its dockyard-release file. DOCKER_VERSION in the
// same file is Docker's, which the Windows engine also updates on its own.
static class EngineRelease
{
    public const string File = "dockyard-release";

    // The release an engine asset is from, by its name: dockyard-guest-0.15.1-x86_64.tar.gz is 0.15.1. The architecture is
    // cut off first, or x86 would read as a prerelease.
    public static SemVer OfAsset(string path) =>
        SemVer.Find(System.Text.RegularExpressions.Regex.Replace(Path.GetFileName(path), @"-(x86_64|aarch64)\.tar\.gz$", "")) ?? throw new InvalidOperationException($"{Path.GetFileName(path)} names no engine release");

    public static SemVer? Version(string? release) => release?.Split('\n')
        .Where(l => l.StartsWith("VERSION=", StringComparison.Ordinal))
        .Select(l => SemVer.Find(l["VERSION=".Length..].Trim()))
        .FirstOrDefault();
}
