using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ImportSettings : CommandSettings
{
    [CommandOption("--from <endpoint>")]
    [Description("The engine to copy from instead of Docker Desktop: unix://, npipe:// or tcp://")]
    public string? From { get; init; }
}
