using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class UpdateSettings : ListSettings
{
    [CommandArgument(0, "[component]")]
    [Description("Only these, by the name component ls shows; without one, everything with an update")]
    public string[] Components { get; init; } = [];

    [CommandOption("--check")]
    [Description("Only list the versions and what has an update, of all components or the ones named; update nothing. With -q, the names of those with an update")]
    public bool Check { get; init; }

    public override ValidationResult Validate() =>
        (Json || Quiet) && !Check ? ValidationResult.Error("--format and --quiet go with --check") : base.Validate();
}
