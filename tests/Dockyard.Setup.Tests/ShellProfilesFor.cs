namespace Dockyard.Setup.Tests;

static class ShellProfilesFor
{
    public static ShellProfiles Nothing { get; } = new() { Available = () => [], Add = (_, _, _) => { }, Remove = (_, _, _) => { }, Missing = (_, _) => [] };
}
