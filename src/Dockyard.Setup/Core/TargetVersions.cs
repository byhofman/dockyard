namespace Dockyard.Core;

// The versions the user holds components at, read from the settings each time so that a change applies at once.
static class TargetVersions
{
    public const string Flag = "--versions";

    public static SemVer? Of(CliTool tool) => Of(Settings.Load(), tool.Id);

    public static SemVer? Of(Component id) => Of(Settings.Load(), id);

    public static SemVer? Of(Settings settings, Component id) =>
        settings.TargetVersions.TryGetValue(ComponentIds.Name(id), out var text) ? SemVer.Find(text) : null;

    public static IReadOnlyDictionary<Component, SemVer> All(Settings settings) =>
        Enum.GetValues<Component>().Where(c => Of(settings, c) is not null).ToDictionary(c => c, c => Of(settings, c)!);

    // For the administrator step, which may run under another account and so with other settings.
    public static IReadOnlyList<string> Arguments(IReadOnlyDictionary<Component, SemVer> versions) =>
        versions.Count == 0 ? [] : [Flag, string.Join(',', versions.Select(v => $"{ComponentIds.Name(v.Key)}={v.Value}"))];

    public static IReadOnlyDictionary<Component, SemVer> Parse(string? argument)
    {
        Dictionary<Component, SemVer> versions = [];
        foreach (var part in (argument ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Split('=') is not [var name, var text] || !Enum.TryParse<Component>(name, out var id) || Exact(text) is not { } version)
                throw new ArgumentException($"{part} is not a component and its version");
            versions[id] = version;
        }
        return versions;
    }

    // The whole text as a version: what comes from a person or a command line ends up in another program's arguments.
    public static SemVer? Exact(string text) => SemVer.Find(text) is { } version && version.ToString() == text ? version : null;
}
