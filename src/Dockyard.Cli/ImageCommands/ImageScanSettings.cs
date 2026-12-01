using System.ComponentModel;
using Dockyard.Engine;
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
