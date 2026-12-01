namespace Dockyard.Kind;

// In this order: definitions before what uses them, volumes bound before a workload could claim new ones, webhooks last
// so they judge nothing before their own pods run.
enum RestoreStep { Crds, ClusterScoped, Claims, HelmReleases, Namespaced, Webhooks }
