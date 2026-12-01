using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ConfigFileSettings : ConfigSettings
{
    [CommandOption("-f|--file <file>")]
    [Description("A daemon.json, or - for standard input")]
    public string File { get; init; } = "";

    public override ValidationResult Validate() => File.Length > 0 ? ValidationResult.Success() : ValidationResult.Error("--file is required");
}
