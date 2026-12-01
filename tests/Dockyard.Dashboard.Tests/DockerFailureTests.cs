namespace Dockyard.Dashboard.Tests;

// A docker command that fails, here for a context that does not exist, fails the change with docker's own error.
public sealed class DockerFailureTests
{
    const string NoContext = "dockyard-test-no-such-context";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Changing_the_default_storage_class_fails_with_dockers_error(bool isDefault)
    {
        if (CliLocator.Locate("docker") is null) { Assert.Skip("No docker CLI"); return; }
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => SharedStorage.KindDefault(new ClusterShell(NoContext, "dev"), isDefault));
        Assert.Contains("in dev: ", e.Message);
        Assert.Contains(NoContext, e.Message);
    }
}
