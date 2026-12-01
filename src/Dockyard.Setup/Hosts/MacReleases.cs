using Dockyard.Core;

namespace Dockyard.Hosts;

// What the Mac downloads: the pinned Docker tools for arm64 and the assets of Dockyard's own releases.
static class MacReleases
{
    public static Release Cli => Pinned.Docker("mac", "aarch64", "tgz");
    public static Release Compose => Pinned.Compose("docker-compose-darwin-aarch64");
    public static Release Buildx => Pinned.Buildx("darwin-arm64");
    public static Release CredentialHelper => Pinned.CredentialHelper("osxkeychain", "darwin-arm64");
    // The VM's network; dockyard-host looks for it here when its own folder has none.
    public static Release Gvproxy => Pinned.Gvproxy("gvproxy-darwin");

    // Each from the release of the component that owns it: Dockyard.app the dashboard's, Dockyard Tray.app the tray's, the
    // command and dockyard-host the CLI's, and the VM files the engine's.
    public const string BundleZip = @"^Dockyard-[\d.]+-macos\.zip$";
    public const string TrayZip = @"^Dockyard-Tray-[\d.]+-macos\.zip$";
    public const string CliAsset = @"^dockyard-macos-arm64$";
    public const string HostAsset = @"^dockyard-host-macos-arm64$";

    // The Docker version in the VM image's release file.
    public static SemVer? DockerVersion(string release) => release.Split('\n')
        .Where(l => l.StartsWith("DOCKER_VERSION=", StringComparison.Ordinal))
        .Select(l => Version.TryParse(l["DOCKER_VERSION=".Length..].Trim(), out var v) ? v : null)
        .FirstOrDefault();
}
