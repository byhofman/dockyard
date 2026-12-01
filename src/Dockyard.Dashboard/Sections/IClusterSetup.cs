using Dockyard.Kind;

namespace Dockyard.Dashboard.Sections;

// What the clusters screen needs of Dockyard's setup: the agent told what the clusters want, the local CA for
// cert-manager, and the issuers of the declared domains.
interface IClusterSetup
{
    Task<string> ClusterCa(string cluster);
    Task PushClusterWants();
    Task<IReadOnlyList<DomainIssuer>> DomainIssuers(string cluster) => Task.FromResult<IReadOnlyList<DomainIssuer>>([]);
}
