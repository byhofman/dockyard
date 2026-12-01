using System.Runtime.CompilerServices;
using Xunit.v3;

namespace Dockyard.InstallTests;

// Every install test carries this instead of FactAttribute: it adds the Install category and holds both guards, so a test
// cannot forget either.
[AttributeUsage(AttributeTargets.Method)]
public sealed class InstallFactAttribute : FactAttribute, ITraitAttribute
{
    public InstallFactAttribute(InstallOs os, [CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber) => Skip = Gate.SkipReason(os, Gate.Current, Gate.Flag("DOCKYARD_INSTALL_TESTS"));

    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new("Category", "Install")];
}
