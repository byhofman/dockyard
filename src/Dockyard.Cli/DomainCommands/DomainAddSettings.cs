using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class DomainAddSettings : DomainSettings
{
    [CommandOption("--even-if-public")]
    [Description("Declare it even though it exists in public DNS: this computer then gets Dockyard's answers for it instead")]
    public bool EvenIfPublic { get; init; }
}
