using System.ComponentModel;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class CtxSettings : CommandSettings
{
    [CommandArgument(0, "[context]")]
    [Description("The kube context; asked for when not given")]
    public string? Context { get; init; }
}
