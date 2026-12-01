using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class SettingDescribeSettings : DescribeSettings
{
    [CommandArgument(0, "<key>")]
    [Description("A setting, by the key settings ls shows")]
    public string Key { get; init; } = "";
}
