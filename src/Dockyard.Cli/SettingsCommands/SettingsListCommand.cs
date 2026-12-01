using System.Text.Json.Nodes;
using Dockyard.Setup;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class SettingsListCommand(CliEnvironment env) : Command<ListSettings>
{
    public override int Execute(CommandContext context, ListSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var list = new CliList("KEY", "VALUE", "CHOICES", "SETTING");
        foreach (var definition in setup.SettingDefinitions)
        {
            var value = Value(setup, definition);
            list.Add(definition.Key, [definition.Key, value ?? "daemon.json", Choices(definition), $"{Title(definition)}: {definition.Description}"], Json(definition, value));
        }
        list.Write(env.Console, s);
        return 0;
    }

    static string? Value(DockyardSetup setup, SettingDefinition definition) =>
        definition.Kind == SettingKind.EngineFile ? null : setup.GetSetting(definition.Key);

    static string Title(SettingDefinition definition) =>
        $"{definition.Title}{(SettingDefinitions.ShowsLinuxEngineOnly(definition) ? " (Linux engine only)" : "")}";

    internal static string Choices(SettingDefinition definition) => definition.Kind switch
    {
        SettingKind.Toggle => "on, off",
        SettingKind.Choice or SettingKind.Many => string.Join(", ", definition.Choices ?? []),
        _ => "a file",
    };

    static JsonArray? ChoiceList(SettingDefinition definition) =>
        definition.Kind == SettingKind.EngineFile ? null : CliList.Strings(Choices(definition).Split(", "));

    static JsonObject Json(SettingDefinition definition, string? value) => new()
    {
        ["key"] = definition.Key,
        ["value"] = value,
        ["choices"] = ChoiceList(definition),
        ["title"] = definition.Title,
        ["description"] = definition.Description,
        ["group"] = definition.Group,
        ["linuxEngineOnly"] = SettingDefinitions.ShowsLinuxEngineOnly(definition),
        ["needsAdmin"] = definition.NeedsAdmin,
    };

    internal static CliDetails Details(DockyardSetup setup, SettingDefinition definition)
    {
        var value = Value(setup, definition);
        var choices = definition is { Kind: SettingKind.Choice or SettingKind.Many, ChoiceTitles: { } titles }
            ? string.Join(", ", (definition.Choices ?? []).Zip(titles, (c, t) => $"{c} ({t})"))
            : Choices(definition);
        var engine = definition.Key.StartsWith(SettingDefinitions.EngineFilePrefix, StringComparison.Ordinal) ? definition.Key[SettingDefinitions.EngineFilePrefix.Length..] : null;
        return new CliDetails()
            .Add("Key", "key", definition.Key)
            .Add("Setting", "title", Title(definition))
            .Add("Value", "value", value, value ?? $"a daemon.json: dockyard config show --engine {engine}")
            .Add("Choices", "choices", ChoiceList(definition), choices)
            .Add("Group", "group", definition.Group)
            .Add("Linux engine only", "linuxEngineOnly", SettingDefinitions.ShowsLinuxEngineOnly(definition))
            .Add("Asks for administrator approval", "needsAdmin", definition.NeedsAdmin)
            .Add("Description", "description", definition.Description)
            .Add("Change it", "change", engine is null ? $"dockyard settings set {definition.Key} <value>" : $"dockyard config edit --engine {engine}");
    }
}
