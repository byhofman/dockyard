namespace Dockyard.Kind;

// How kind and its cloud provider mark their containers.
static class KindLabels
{
    public const string Cluster = Engine.ContainerLabels.KindCluster;
    public const string LoadBalancerCluster = Engine.KindCloudProvider.ClusterLabel;
    public const string ForwarderCluster = Engine.KindForwarder.ClusterLabel;
}
