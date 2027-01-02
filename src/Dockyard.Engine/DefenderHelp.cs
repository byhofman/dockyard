namespace Dockyard.Engine;

// What to say when Windows blocks one of Dockyard's files, and how to allow it. Allowing is the user's decision and never
// done here: Dockyard's Windows builds are not signed, and each machine has Defender set its own way.
public static class DefenderHelp
{
    public static string NotStarted(string file) =>
        $"Windows did not let {file} start. Microsoft Defender may block a file that is not signed or too new to be known. "
        + $"{HowToAllow($"Add-MpPreference -AttackSurfaceReductionOnlyExclusions {Quoted(file)}")}";

    public static string EngineFoldersBlocked(string dockerd) =>
        "Microsoft Defender's Controlled Folder Access may be keeping the Windows engine from unpacking images. "
        + HowToAllow($"Add-MpPreference -ControlledFolderAccessAllowedApplications {Quoted(dockerd)}");

    static string HowToAllow(string command) =>
        $"On a managed device, ask your administrator to allow it; on your own, run this in PowerShell as administrator: {command}";

    static string Quoted(string value) => "'" + value.Replace("'", "''") + "'";
}
