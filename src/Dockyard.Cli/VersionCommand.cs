using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Dockyard.Setup;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

// As docker version: this command, and each engine as it reports itself. dockyard --version stays the bare number.
sealed class VersionCommand(CliEnvironment env) : AsyncCommand<DescribeSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, DescribeSettings s, CancellationToken cancellation)
    {
        using var setup = env.Setup();
        var engines = new List<(string Id, EngineStatus Status)>();
        if (setup.IsInstalled)
            foreach (var engine in setup.Engines) engines.Add((engine.Id, await setup.Status(engine.Id)));
        var details = new CliDetails()
            .Add("Dockyard", "dockyard", Commands.Version)
            .Add("OS", "os", $"{RuntimeInformation.OSDescription.Trim()} ({RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()})")
            .AddJson("engines", new JsonArray([.. engines.Select(e => (JsonNode?)new JsonObject
            {
                ["engine"] = e.Id,
                ["running"] = e.Status.Running,
                ["version"] = e.Status.Version,
                ["platform"] = e.Status.Platform,
            })]));
        if (!setup.IsInstalled) details.AddText("Engines", "none: Dockyard is not installed");
        foreach (var (id, status) in engines)
            details.AddText($"Engine {id}", status.Running ? $"{status.Version ?? "version unknown"}, {status.Platform ?? "-"}, running" : "stopped");
        details.Write(env.Console, s);
        return 0;
    }
}
