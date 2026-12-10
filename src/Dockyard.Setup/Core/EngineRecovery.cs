namespace Dockyard.Core;

// What dockyard-host did about a Linux engine that stopped without being asked, or that stopped answering, as one line
// on its pipe or the Mac's run/vm.sock; the tray and the
// dashboard show Text.
public sealed record EngineRecovery(RecoveryState State, string Text)
{
    static readonly (RecoveryState State, string Word)[] Words =
    [
        (RecoveryState.Starting, Engine.VmControl.RecoveryStarting), (RecoveryState.Restarted, Engine.VmControl.RecoveryRestarted),
        (RecoveryState.GaveUp, Engine.VmControl.RecoveryGaveUp), (RecoveryState.Unhealthy, Engine.VmControl.RecoveryUnhealthy),
    ];

    public string Wire() => $"{Words.First(w => w.State == State).Word} {Text}";

    public static EngineRecovery? Parse(string? line)
    {
        if (line?.Split(' ', 2) is not [var word, var text]) return null;
        return Words.Where(w => w.Word == word).Select(w => new EngineRecovery(w.State, text)).FirstOrDefault();
    }
}
