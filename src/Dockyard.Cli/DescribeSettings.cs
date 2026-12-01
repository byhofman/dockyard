using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

class DescribeSettings : CommandSettings
{
    [CommandOption("--format <format>")]
    [Description("text, or json for scripts")]
    public string Format { get; init; } = "text";

    public bool Json => Format == "json";

    public override ValidationResult Validate() =>
        Format is "text" or "json" ? ValidationResult.Success() : ValidationResult.Error("--format is text or json");
}
