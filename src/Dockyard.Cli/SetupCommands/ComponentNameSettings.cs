using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

class ComponentNameSettings : CommandSettings
{
    [CommandArgument(0, "<flag>")]
    [Description("The component, by the name component ls shows")]
    public string Flag { get; init; } = "";
}
