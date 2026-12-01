using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class ComponentDescribeSettings : DescribeSettings
{
    [CommandArgument(0, "<name>")]
    [Description("The component, by the name component ls shows")]
    public string Name { get; init; } = "";
}
