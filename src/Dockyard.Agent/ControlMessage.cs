using Dockyard.Engine;

namespace Dockyard.Agent;

sealed class ControlMessage
{
    public string Type { get; set; } = "";
    public List<PublishedPort>? Ports { get; set; }
    public long? TotalKb { get; set; }
    public long? AvailableKb { get; set; }
    public long? UnixNs { get; set; }
    // From the Mac: free memory after this long idle, 0 for never. To it: how long the engine has been idle, none while in use.
    public long? FreeAfterSeconds { get; set; }
    public long? IdleSeconds { get; set; }
}
