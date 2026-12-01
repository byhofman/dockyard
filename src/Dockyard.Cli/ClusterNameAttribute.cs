using Dockyard.Kind;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Dockyard.Cli;

// The one cluster-name rule of the CLI: kind's. Every cluster command's <name> carries it, checked before the command runs.
[AttributeUsage(AttributeTargets.Property)]
sealed class ClusterNameAttribute() : ParameterValidationAttribute(Message)
{
    public const string Message = "A cluster name is lower case letters, digits, . and -";
    public const string Description = "The cluster: lower case letters, digits, . and -";

    public override ValidationResult Validate(CommandParameterContext context) =>
        context.Value is string name && KindNames.IsValid(name) ? ValidationResult.Success() : ValidationResult.Error(Message);
}
