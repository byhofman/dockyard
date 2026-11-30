namespace Dockyard.Setup;

// A Toggle is "on" or "off"; a Choice one of Choices, which a screen shows as ChoiceTitles where there are any; Many one or
// more of them, separated by commas; an EngineFile the engine's daemon.json. Group is the heading a front end shows it
// under, and a group's settings come one after the other.
public sealed record SettingDefinition(string Key, string Title, string Description, SettingKind Kind, IReadOnlyList<string>? Choices, bool LinuxEngineOnly, bool NeedsAdmin, string Group = "", IReadOnlyList<string>? ChoiceTitles = null);

public enum SettingKind { Toggle, Choice, Many, Text, EngineFile }
