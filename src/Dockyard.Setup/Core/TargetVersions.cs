namespace Dockyard.Core;

// The versions the user holds components at, read from the settings each time so that a change applies at once.
static class TargetVersions
{
    public static SemVer? Of(CliTool tool) => Of(Settings.Load(), tool.Id);

    public static SemVer? Of(Settings settings, Component id) =>
        settings.TargetVersions.TryGetValue(ComponentIds.Name(id), out var text) ? SemVer.Find(text) : null;
}
