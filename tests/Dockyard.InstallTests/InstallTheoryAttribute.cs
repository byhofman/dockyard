using System.Runtime.CompilerServices;
using Xunit.v3;

namespace Dockyard.InstallTests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class InstallTheoryAttribute : TheoryAttribute, ITraitAttribute
{
    public InstallTheoryAttribute(InstallOs os, [CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber) => Skip = Gate.SkipReason(os, Gate.Current, Gate.Flag("DOCKYARD_INSTALL_TESTS"));

    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new("Category", "Install")];
}
