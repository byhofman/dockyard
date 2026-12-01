namespace Dockyard.Agent;

// What a ControlMessage is, on the control port between the agent and the Mac's dockyard-host.
static class ControlTypes
{
    // To the Mac.
    public const string Ports = "ports";
    public const string Memory = "memory";
    // From the Mac.
    public const string Clock = "clock";
    public const string Saver = "saver";
    public const string Stop = "stop";
}
