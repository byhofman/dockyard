using System.Runtime.CompilerServices;
using Xunit;
using Xunit.v3;

namespace Dockyard.Tests.Shared;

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
