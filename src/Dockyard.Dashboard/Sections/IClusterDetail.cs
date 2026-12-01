namespace Dockyard.Dashboard.Sections;

// A picked cluster's details, as IClusterRows makes them.
interface IClusterDetail : IDisposable
{
    string Name { get; }
}
