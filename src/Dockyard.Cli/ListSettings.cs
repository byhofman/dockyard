using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

class ListSettings : CommandSettings
{
    [CommandOption("--format <format>")]
    [Description("table, or json for scripts")]
    public string Format { get; init; } = "table";

    [CommandOption("-q|--quiet")]
    [Description("Only the names, one per line")]
    public bool Quiet { get; init; }

    public bool Json => Format == "json";

    public override ValidationResult Validate() =>
        Format is not ("table" or "json") ? ValidationResult.Error("--format is table or json")
        : Quiet && Json ? ValidationResult.Error("--quiet and --format json do not go together")
        : ValidationResult.Success();
}
