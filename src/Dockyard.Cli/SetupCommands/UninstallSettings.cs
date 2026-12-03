using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class UninstallSettings : CommandSettings
{
    [CommandOption("--silent")]
    [Description("Do not ask anything, also in a terminal")]
    public bool Silent { get; init; }

    [CommandOption("--remove-data")]
    [Description("Remove the images and containers too; they stay otherwise")]
    public bool RemoveData { get; init; }

    [CommandOption("--keep <name>")]
    [Description("Leave this component installed and working, such as an engine, docker, compose, buildx, kind, kubectl or helm; repeat it or separate names with commas")]
    public string[] Keep { get; init; } = [];
}
