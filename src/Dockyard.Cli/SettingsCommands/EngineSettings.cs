using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class EngineSettings : CommandSettings
{
    [CommandArgument(0, "<engine>")]
    [Description("linux, or win on Windows")]
    public string Engine { get; init; } = "";
}
