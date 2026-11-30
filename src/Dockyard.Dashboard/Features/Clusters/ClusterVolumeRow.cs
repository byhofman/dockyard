namespace Dockyard.Dashboard.Features.Clusters;

// A volume or waiting claim as the cluster's Storage tab lists it, with the folder this computer opens its files in.
sealed record ClusterVolumeRow(ClusterVolume Volume, string? HostFolder)
{
    public string Title => Volume.ClaimText == "-" ? Volume.Name ?? "-" : Volume.ClaimText;
    public string Status => Volume.Status;
    public bool IsBound => Volume.IsBound;
    public string Summary => Volume.Summary;
    public string Where => Volume.Where;
    public bool HasHostFolder => HostFolder is not null;
}
