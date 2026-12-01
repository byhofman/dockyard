using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ComponentRemoveSettings : ComponentNameSettings
{
    [CommandOption("--remove-data")]
    [Description("Take the images and containers of an engine along")]
    public bool RemoveData { get; init; }
}
