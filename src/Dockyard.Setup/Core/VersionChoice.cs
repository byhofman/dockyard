namespace Dockyard.Core;

// Why a component has no version to choose: what its source offers decides, not Dockyard.
static class VersionChoice
{
    public const string DockerBuilds = "Docker publishes no checksums for its builds, so Dockyard brings only the version it was released with.";
}
