namespace Dockyard.Engine;

// The lines setup sends to the Mac's dockyard-host on run/vm.sock, and its replies. A command is one line; the
// helper answers one line and closes. A stop says who asks for it after a space, so the helper's log says who stopped
// the engine.
public static class VmControl
{
    public const string Status = "status";
    public const string Start = "start";
    public const string Stop = "stop";
    // Stops the VM for an update or new settings and keeps the helper: the app that asked starts it again, or, should
    // that app be gone before it does, the helper does after a while, and reports it.
    public const string StopToRestart = "stop-to-restart";
    public const string Recovery = "recovery";

    public const string Starting = "starting";
    public const string Stopping = "stopping";
    public const string Unknown = "unknown command";

    // The reply to Recovery: a word, a space and the text the apps show, or NoRecovery.
    public const string NoRecovery = "none";
    public const string RecoveryUnhealthy = "unhealthy";
    public const string RecoveryStarting = "starting";
    public const string RecoveryRestarted = "restarted";
    public const string RecoveryGaveUp = "gave-up";

    public static string StopBy(string requester) => $"{Stop} {requester}";
    public static string StopToRestartBy(string requester) => $"{StopToRestart} {requester}";
}
