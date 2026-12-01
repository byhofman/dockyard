using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

sealed class HttpsSettings : CommandSettings
{
    [CommandArgument(0, "<on|off>")]
    public string State { get; init; } = "";

    public override ValidationResult Validate() => State is "on" or "off" ? ValidationResult.Success() : ValidationResult.Error("https takes on or off");
}
