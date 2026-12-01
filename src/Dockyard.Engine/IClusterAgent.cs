namespace Dockyard.Engine;

public interface IClusterAgent
{
    Task SetClusterWantsAsync(IReadOnlyList<ClusterWant> wants, CancellationToken ct = default);
    Task<ClusterServicesStatus> ClusterStatusAsync(CancellationToken ct = default);
}
