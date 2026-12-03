using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

class ConfigSettings : CommandSettings
{
    [CommandOption("--engine <engine>")]
    [Description("linux or win (Windows); the active engine without it")]
    public string? Engine { get; init; }
}
