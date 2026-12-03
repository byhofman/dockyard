namespace Dockyard.Engine;

// The lines setup sends to the Mac's dockyard-host on run/vm.sock, and its replies. A command is one line; the
// helper answers one line and closes.
public static class VmControl
{
    public const string Status = "status";
    public const string Start = "start";
    public const string Stop = "stop";

    public const string Starting = "starting";
    public const string Stopping = "stopping";
    public const string Unknown = "unknown command";
}
