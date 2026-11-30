using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dockyard.Engine;
using Dockyard.Kind;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ImageScanSettings : CommandSettings
{
    [CommandArgument(0, "<image>")]
    [Description("An image on the Linux engine, such as myapp:1.0")]
    public string Image { get; init; } = "";

    [CommandOption("--fail-on <severity>")]
    [Description("Exit with 3 when a vulnerability is this severe or worse: critical, high, medium, low, negligible")]
    public string? FailOn { get; init; }

    [CommandOption("--severity <severity>")]
    [Description("List only vulnerabilities this severe or worse; the counts stay complete")]
    public string? Severity { get; init; }

    [CommandOption("--format <format>")]
    [Description("table, or json for scripts")]
    public string Format { get; init; } = "table";

    public Engine.Severity? FailOnSeverity => VulnerabilityScanner.ParseSeverity(FailOn);
    public Engine.Severity Lowest => VulnerabilityScanner.ParseSeverity(Severity) ?? Engine.Severity.Unknown;

    public override ValidationResult Validate() =>
        string.IsNullOrWhiteSpace(Image) ? ValidationResult.Error("Name an image")
        : FailOn is not null && FailOnSeverity is null ? ValidationResult.Error("--fail-on is critical, high, medium, low or negligible")
        : Severity is not null && VulnerabilityScanner.ParseSeverity(Severity) is null ? ValidationResult.Error("--severity is critical, high, medium, low or negligible")
        : Format is not ("table" or "json") ? ValidationResult.Error("--format is table or json")
        : ValidationResult.Success();
}

sealed class ImageScanCommand(CliEnvironment env) : AsyncCommand<ImageScanSettings>
{
    public const int VulnerabilitiesFound = 3;

    public override async Task<int> ExecuteAsync(CommandContext context, ImageScanSettings s, CancellationToken cancellation)
    {
        await Clusters.RequireLinuxEngine("Scans run");
        var (hasDatabase, _, _) = await SharedStorage.Docker(["--context", Clusters.Context, "volume", "inspect", VulnerabilityScanner.DatabaseVolume]);
        env.Error.WriteLine(hasDatabase == 0 ? "Updating Grype's vulnerability database…" : VulnerabilityScanner.FirstScanNote);
        var (exit, _, error) = await SharedStorage.Docker(VulnerabilityScanner.UpdateArgs(Clusters.Context));
        if (exit != 0) throw new InvalidOperationException($"Grype's vulnerability database could not be updated: {VulnerabilityScanner.Failure(error)}");
        env.Error.WriteLine($"Scanning {s.Image}…");
        (exit, var output, error) = await SharedStorage.Docker(VulnerabilityScanner.ScanArgs(Clusters.Context, s.Image));
        if (exit != 0) throw new InvalidOperationException($"{s.Image} could not be scanned: {VulnerabilityScanner.Failure(error)}");
        var report = VulnerabilityScanner.Parse(s.Image, output);
        var writer = env.Console.Profile.Out.Writer;
        if (s.Format == "json") writer.WriteLine(Json(report).ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        else foreach (var line in Lines(report, s.Lowest, System.Console.IsOutputRedirected ? null : env.Console.Profile.Width)) writer.WriteLine(line);
        writer.Flush();
        return s.FailOnSeverity is { } failOn && report.Any(failOn) ? VulnerabilitiesFound : 0;
    }

    internal static IReadOnlyList<string> Lines(ScanReport report, Engine.Severity lowest, int? width)
    {
        List<string> lines = [$"{report.Image}: {report.Summary}"];
        var shown = report.Vulnerabilities.Where(v => v.Severity >= lowest).ToList();
        if (shown.Count == 0) return lines;
        var table = new CliTable("SEVERITY", "ID", "PACKAGE", "INSTALLED", "FIXED", "LINK");
        foreach (var v in shown) table.Add(v.Severity.ToString().ToLowerInvariant(), v.Id, v.Package, v.Installed, v.FixedText, v.Url);
        lines.Add("");
        lines.AddRange(table.Lines(width));
        return lines;
    }

    internal static JsonObject Json(ScanReport report) => new()
    {
        ["image"] = report.Image,
        ["counts"] = new JsonObject(VulnerabilityScanner.Severities.Select(s => KeyValuePair.Create(s.ToString().ToLowerInvariant(), (JsonNode?)report.Count(s)))),
        ["vulnerabilities"] = new JsonArray([.. report.Vulnerabilities.Select(v => (JsonNode?)new JsonObject
        {
            ["id"] = v.Id,
            ["severity"] = v.Severity.ToString().ToLowerInvariant(),
            ["package"] = v.Package,
            ["type"] = v.Type,
            ["installed"] = v.Installed,
            ["fixed"] = v.Fixed,
            ["url"] = v.Url,
        })]),
    };
}
