using Dockyard.Engine;

namespace Dockyard.Agent;

// The engine as the cluster services need it: the containers, and running, starting and removing Dockyard's own.
interface IClusterEngine
{
    Task<IReadOnlyList<ContainerSummary>> List(CancellationToken ct);
    // Pulls the image when it is not there; a container that was made but would not start is removed again.
    Task Run(ServiceContainerSpec spec, CancellationToken ct);
    Task Start(string id, CancellationToken ct);
    Task Remove(string id, CancellationToken ct);
    Task Connect(string network, string id, CancellationToken ct);
}
