using System.ComponentModel;
using System.Text.Json.Nodes;
using Dockyard.Core;
using Dockyard.Hosts;
using Dockyard.Setup;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

class SettingKeySettings : CommandSettings
{
    [CommandArgument(0, "<key>")]
    [Description("A setting, by the key settings ls shows")]
    public string Key { get; init; } = "";
}

sealed class SettingSetSettings : SettingKeySettings
{
    [CommandArgument(1, "[value]")]
    [Description("on or off, one of the choices, or for shells several, separated by commas; an engine's settings open in your editor without one")]
    public string? Value { get; init; }
}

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

sealed class SettingDescribeSettings : DescribeSettings
{
    [CommandArgument(0, "<key>")]
    [Description("A setting, by the key settings ls shows")]
    public string Key { get; init; } = "";
}

sealed class SettingsDescribeCommand(CliEnvironment env) : Command<SettingDescribeSettings>
{
    public override int Execute(CommandContext context, SettingDescribeSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var definition = setup.SettingDefinitions.FirstOrDefault(d => d.Key == s.Key)
            ?? throw new UsageException($"There is no setting {s.Key}. Settings: {string.Join(", ", setup.SettingDefinitions.Select(d => d.Key))}");
        SettingsListCommand.Details(setup, definition).Write(env.Console, s);
        return 0;
    }
}

sealed class SettingsGetCommand(CliEnvironment env) : Command<SettingKeySettings>
{
    public override int Execute(CommandContext context, SettingKeySettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        env.Console.WriteLine(setup.GetSetting(s.Key));
        return 0;
    }
}

sealed class SettingsSetCommand(CliEnvironment env) : AsyncCommand<SettingSetSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, SettingSetSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        if (s.Key.StartsWith(SettingDefinitions.EngineFilePrefix, StringComparison.Ordinal))
        {
            if (s.Value is not null) throw new ArgumentException("An engine's settings are a file: dockyard config apply --file <file>, or leave the value out to edit them");
            return await ConfigEdit.Run(setup, s.Key[SettingDefinitions.EngineFilePrefix.Length..], env);
        }
        await setup.SetSetting(s.Key, s.Value ?? throw new UsageException($"{s.Key} needs a value"), new ProgressRenderer(env.Console, env.Error));
        return 0;
    }
}

sealed class EngineSettings : CommandSettings
{
    [CommandArgument(0, "<engine>")]
    [Description("linux, or win on Windows")]
    public string Engine { get; init; } = "";
}

sealed class EngineListCommand(CliEnvironment env) : AsyncCommand<ListSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ListSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var active = setup.ActiveEngine();
        var list = new CliList("ENGINE", "NAME", "STATE", "VERSION", "CONTAINERS", "DOCKER CONTEXT", "ENDPOINT");
        foreach (var engine in setup.Engines)
        {
            var status = await setup.Status(engine.Id);
            list.Add(engine.Id, [engine.Id == active ? $"{engine.Id} *" : engine.Id, engine.Title, State(status), status.Version, Containers(status), engine.Context, engine.Endpoint],
                Json(engine, status, engine.Id == active));
        }
        list.Write(env.Console, s);
        return 0;
    }

    static string State(EngineStatus status) => status.Running ? "running" : "stopped";

    static string? Containers(EngineStatus status) =>
        status.Containers is { } all ? $"{status.RunningContainers} of {all} running" : null;

    static JsonObject Json(EngineInfo engine, EngineStatus status, bool active) => new()
    {
        ["engine"] = engine.Id,
        ["title"] = engine.Title,
        ["active"] = active,
        ["running"] = status.Running,
        ["version"] = status.Version,
        ["platform"] = status.Platform,
        ["containers"] = status.Containers,
        ["runningContainers"] = status.RunningContainers,
        ["dockerContext"] = engine.Context,
        ["endpoint"] = engine.Endpoint,
    };

    internal static CliDetails Details(EngineInfo engine, EngineStatus status, bool active) => new CliDetails()
        .Add("Engine", "engine", engine.Id)
        .Add("Name", "title", engine.Title)
        .Add("About", "subtitle", engine.Subtitle)
        .Add("State", "running", status.Running, State(status))
        .Add("Docker uses it", "active", active)
        .Add("Version", "version", status.Version)
        .Add("Platform", "platform", status.Platform)
        .Add("Containers", "containers", status.Containers, status.Containers?.ToString())
        .Add("Running containers", "runningContainers", status.RunningContainers, status.RunningContainers?.ToString())
        .Add("Docker context", "dockerContext", engine.Context)
        .Add("Endpoint", "endpoint", engine.Endpoint);
}

sealed class EngineDescribeSettings : DescribeSettings
{
    [CommandArgument(0, "<engine>")]
    [Description("linux, or win on Windows")]
    public string Engine { get; init; } = "";
}

sealed class EngineDescribeCommand(CliEnvironment env) : AsyncCommand<EngineDescribeSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EngineDescribeSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var status = await setup.Status(s.Engine);
        var engine = setup.Engines.First(e => e.Id == s.Engine);
        EngineListCommand.Details(engine, status, engine.Id == setup.ActiveEngine()).Write(env.Console, s);
        return 0;
    }
}

sealed class EngineStartCommand(CliEnvironment env) : AsyncCommand<EngineSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EngineSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.StartEngine(s.Engine);
        env.Console.WriteLine($"{s.Engine} runs");
        return 0;
    }
}

sealed class EngineStopCommand(CliEnvironment env) : AsyncCommand<EngineSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EngineSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.StopEngine(s.Engine);
        env.Console.WriteLine($"{s.Engine} is stopped");
        return 0;
    }
}

sealed class EngineUseCommand(CliEnvironment env) : AsyncCommand<EngineSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EngineSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.UseEngine(s.Engine);
        env.Console.WriteLine($"docker uses {s.Engine}");
        return 0;
    }
}

class ConfigSettings : CommandSettings
{
    [CommandOption("--engine <engine>")]
    [Description("linux or win (Windows); the active engine without it")]
    public string? Engine { get; init; }
}

sealed class ConfigFileSettings : ConfigSettings
{
    [CommandOption("-f|--file <file>")]
    [Description("A daemon.json, or - for standard input")]
    public string File { get; init; } = "";

    public override ValidationResult Validate() => File.Length > 0 ? ValidationResult.Success() : ValidationResult.Error("--file is required");
}

static class EngineFile
{
    public static string Key(DockyardSetup setup, string? engine) => SettingDefinitions.EngineFilePrefix + (engine ?? setup.ActiveEngine());
}

sealed class ConfigShowCommand(CliEnvironment env) : Command<ConfigSettings>
{
    public override int Execute(CommandContext context, ConfigSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        env.Console.WriteLine(setup.GetSetting(EngineFile.Key(setup, s.Engine)));
        return 0;
    }
}

sealed class ConfigValidateCommand(CliEnvironment env) : AsyncCommand<ConfigFileSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ConfigFileSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var key = EngineFile.Key(setup, s.Engine);
        var json = Files.Read(s.File)!;
        if (await setup.CheckSetting(key, json) is { } problem)
        {
            env.Error.WriteLine(problem);
            return 1;
        }
        foreach (var overridden in setup.Overridden(key, json)) env.Console.WriteLine($"{overridden}: Dockyard sets this one itself, so yours is replaced");
        env.Console.WriteLine("The engine accepts these settings");
        return 0;
    }
}

sealed class ConfigApplyCommand(CliEnvironment env) : AsyncCommand<ConfigFileSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ConfigFileSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.SetSetting(EngineFile.Key(setup, s.Engine), Files.Read(s.File)!, new ProgressRenderer(env.Console, env.Error));
        return 0;
    }
}

sealed class ConfigEditCommand(CliEnvironment env) : AsyncCommand<ConfigSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ConfigSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        return await ConfigEdit.Run(setup, s.Engine ?? setup.ActiveEngine(), env);
    }
}

sealed class HttpsSettings : CommandSettings
{
    [CommandArgument(0, "<on|off>")]
    public string State { get; init; } = "";

    public override ValidationResult Validate() => State is "on" or "off" ? ValidationResult.Success() : ValidationResult.Error("https takes on or off");
}

sealed class HttpsCommand(CliEnvironment env) : AsyncCommand<HttpsSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, HttpsSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        await setup.SetSetting(SettingDefinitions.TrustedHttps, s.State, new ProgressRenderer(env.Console, env.Error));
        return 0;
    }
}
