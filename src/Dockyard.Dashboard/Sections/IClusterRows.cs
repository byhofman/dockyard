using System.ComponentModel;
using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Sections;

// The kind clusters as Containers lists them: its toolbar's and banners' cluster actions, starting and stopping a
// cluster's row, and the details shown when one is picked.
interface IClusterRows : INotifyPropertyChanged
{
    Command CreateCommand { get; }
    string Hint { get; }
    Command HintCommand { get; }
    bool MissingKind { get; }
    string LostText { get; }
    bool HasLost { get; }
    Command RemakeLostCommand { get; }
    Command ForgetLostCommand { get; }
    string ServicesError { get; }
    bool HasServicesError { get; }

    Task StartOrStop(KindCluster cluster);
    Task Start(KindCluster cluster);
    Task Stop(KindCluster cluster);

    // The details of a picked cluster, null when it is not one of the clusters; close is called when they should go.
    IClusterDetail? Detail(KindCluster cluster, Action close);
}
