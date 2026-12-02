using Dockyard.Tests.Shared;

namespace Dockyard.Dashboard.Tests;

// A docker command that fails, here for a context that does not exist, fails the change with docker's own error.
[Trait("Kind", "RealCli")]
[Trait("Component", "ClusterStorage")]
public sealed class DockerFailureTests
{
    const string NoContext = "dockyard-test-no-such-context";

    [OptInTheory(OptIn.RealCli)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Changing_the_default_storage_class_fails_with_dockers_error(bool isDefault)
    {
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => SharedStorage.KindDefault(new ClusterShell(NoContext, "dev"), isDefault));
        Assert.Contains("in dev: ", e.Message);
        Assert.Contains(NoContext, e.Message);
    }
}
