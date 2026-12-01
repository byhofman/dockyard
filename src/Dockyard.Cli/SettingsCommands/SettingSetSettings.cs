using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class SettingSetSettings : SettingKeySettings
{
    [CommandArgument(1, "[value]")]
    [Description("on or off, one of the choices, or for shells several, separated by commas; an engine's settings open in your editor without one")]
    public string? Value { get; init; }
}
