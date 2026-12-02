using Dockyard.Core;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Updates")]
public sealed class ExeVersionsTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("dockyard-exe-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Fact]
    public async Task A_version_is_asked_again_only_when_its_file_changed()
    {
        var exe = Path.Combine(dir, "tool.exe");
        await File.WriteAllTextAsync(exe, "one", TestContext.Current.CancellationToken);
        var asked = 0;
        Task<string?> Answer(string version) { asked++; return Task.FromResult<string?>($"tool version v{version}"); }

        Assert.Equal(new Version(1, 2, 3), await ExeVersions.Of(exe, () => Answer("1.2.3")));
        Assert.Equal(new Version(1, 2, 3), await ExeVersions.Of(exe, () => Answer("9.9.9")));
        Assert.Equal(1, asked);

        await File.WriteAllTextAsync(exe, "two, longer", TestContext.Current.CancellationToken);
        Assert.Equal(new Version(1, 3, 0), await ExeVersions.Of(exe, () => Answer("1.3.0")));
        Assert.Equal(2, asked);

        Assert.Equal(new Version(2, 0, 0), await ExeVersions.Of(Path.Combine(dir, "missing.exe"), () => Answer("2.0.0")));
        Assert.Equal(new Version(2, 0, 0), await ExeVersions.Of(Path.Combine(dir, "missing.exe"), () => Answer("2.0.0")));
        Assert.Equal(4, asked);
    }
}
