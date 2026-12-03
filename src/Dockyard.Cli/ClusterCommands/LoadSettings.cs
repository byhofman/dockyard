using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class LoadSettings : CommandSettings
{
    [CommandArgument(0, "<name>")]
    [Description(ClusterNameAttribute.Description)]
    [ClusterName]
    public string Name { get; init; } = "";

    [CommandArgument(1, "<image>")]
    [Description("Images on the Linux engine, such as myapp:1.0")]
    public string[] Images { get; init; } = [];

    public override ValidationResult Validate() =>
        Images.Length == 0 ? ValidationResult.Error("Name at least one image") : ValidationResult.Success();
}
