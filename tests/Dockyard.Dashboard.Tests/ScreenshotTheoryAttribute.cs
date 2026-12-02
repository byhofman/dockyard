using System.Runtime.CompilerServices;
using Xunit.v3;

namespace Dockyard.Dashboard.Tests;

// The prototype's screens drawn for looking at, not tests: each renders the whole window in both themes and two sizes, so
// they run only when DOCKYARD_SCREENSHOTS names the folder they are saved in.
[AttributeUsage(AttributeTargets.Method)]
public sealed class ScreenshotTheoryAttribute : TheoryAttribute, ITraitAttribute
{
    public ScreenshotTheoryAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (Folder is null) Skip = "Screenshots are taken only with DOCKYARD_SCREENSHOTS set to a folder";
    }

    public static string? Folder => Environment.GetEnvironmentVariable("DOCKYARD_SCREENSHOTS") is { Length: > 0 } folder ? folder : null;

    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new("Kind", "Screenshot"), new("Component", "Screens")];
}
