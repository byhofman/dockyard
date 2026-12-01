using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Features.Setup;

sealed class DomainItem(string domain, Action<string> remove)
{
    public string Domain => domain;
    public string Detail => $"ClusterIssuer {CertManager.DomainIssuerName(domain)} in clusters with cert-manager";
    public Command RemoveCommand { get; } = new(() => { remove(domain); return Task.CompletedTask; });
}
