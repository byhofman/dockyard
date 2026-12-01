using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

class DomainSettings : CommandSettings
{
    [CommandArgument(0, "<domain>")]
    [Description("A domain of your own, such as dev.example.com")]
    public string Domain { get; init; } = "";
}
