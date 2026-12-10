using System.Text.Json.Nodes;
using Dockyard.Core;
using Dockyard.Setup;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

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

    static string State(EngineStatus status) => status.Recovery?.State switch
    {
        RecoveryState.Unhealthy => "unhealthy",
        RecoveryState.Starting when !status.Running => "restarting",
        _ => status.Running ? "running" : "stopped",
    };

    // What dockyard-host says while it is not restarted yet, or after it gave up.
    static string? Problem(EngineStatus status) => status.Recovery is { State: not RecoveryState.Restarted } r ? r.Text : null;

    static string? Containers(EngineStatus status) =>
        status.Containers is { } all ? $"{status.RunningContainers} of {all} running" : null;

    static JsonObject Json(EngineInfo engine, EngineStatus status, bool active) => new()
    {
        ["engine"] = engine.Id,
        ["title"] = engine.Title,
        ["active"] = active,
        ["running"] = status.Running,
        ["state"] = State(status),
        ["problem"] = Problem(status),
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
        .Add("Problem", "problem", Problem(status))
        .Add("Docker uses it", "active", active)
        .Add("Version", "version", status.Version)
        .Add("Platform", "platform", status.Platform)
        .Add("Containers", "containers", status.Containers, status.Containers?.ToString())
        .Add("Running containers", "runningContainers", status.RunningContainers, status.RunningContainers?.ToString())
        .Add("Docker context", "dockerContext", engine.Context)
        .Add("Endpoint", "endpoint", engine.Endpoint);
}
