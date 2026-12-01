namespace Dockyard.Kind;

// A declared domain as a cluster gets it: the name for external-dns, and for cert-manager a CA below the domain's root, as
// DockyardSetup.ClusterCa gives one (null when the root's key cannot be read now).
public sealed record DomainIssuer(string Domain, string? Pem);
