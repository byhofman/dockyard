using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ComponentRollbackSettings : ComponentNameSettings
{
    [CommandOption("--force")]
    [Description("Also when that version does not go with the others that are installed")]
    public bool Force { get; init; }
}
