using System.Runtime.CompilerServices;
using Xunit;
using Xunit.v3;

namespace Dockyard.Tests.Shared;

// Tests that reach outside the solution: a real Docker engine, or the docker command installed on this machine. A plain
// dotnet test runs neither, so it never touches the machine's own engine, images or docker config; each kind runs only
// with its variable set to 1.
public enum OptIn { Engine, RealCli }

static class OptInGate
{
    public static string Variable(OptIn kind) => kind switch
    {
        OptIn.Engine => "DOCKYARD_ENGINE_TESTS",
        _ => "DOCKYARD_CLI_TESTS",
    };

    public static string? SkipReason(OptIn kind) => Environment.GetEnvironmentVariable(Variable(kind)) == "1" ? null
        : kind == OptIn.Engine ? $"Runs against a real Docker engine; set {Variable(kind)}=1"
        : $"Runs the docker command on this machine; set {Variable(kind)}=1";
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class OptInFactAttribute : FactAttribute, ITraitAttribute
{
    readonly OptIn kind;

    public OptInFactAttribute(OptIn kind, [CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        this.kind = kind;
        Skip = OptInGate.SkipReason(kind);
    }

    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new("Kind", kind.ToString())];
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class OptInTheoryAttribute : TheoryAttribute, ITraitAttribute
{
    readonly OptIn kind;

    public OptInTheoryAttribute(OptIn kind, [CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        this.kind = kind;
        Skip = OptInGate.SkipReason(kind);
    }

    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new("Kind", kind.ToString())];
}
