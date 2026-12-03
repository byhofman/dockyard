namespace Dockyard.Dashboard.Sections;

// Loading images into a kind cluster, as the Images section offers it.
interface IClusterImages
{
    // The clusters an image can go into now.
    IReadOnlyList<string> RunningClusters { get; }

    void AskLoad(IReadOnlyList<string> images);
}
