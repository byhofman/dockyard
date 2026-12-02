using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Setup;
using Dockyard.Dashboard.Shell;
using Dockyard.Hosts;

namespace Dockyard.Dashboard.Tests;

// The shell as every test builds it: over the recording facade, with the docker command, compose and buildx answering
// without a process, and no registries read from this machine's docker config.
static class TestShell
{
    public static ToolCheck Tools() => new(_ => Task.FromResult(true));

    public static ShellViewModel New(ISetupSource? setup = null, ToolCheck? tools = null, IRegistries? registries = null, HostOs? host = null) =>
        new(setup ?? new RecordingSetup(), tools ?? Tools(), registries ?? Registries(), host);

    public static IRegistries Registries() => new NoRegistries();

    sealed class NoRegistries : IRegistries
    {
        public Task<IReadOnlyList<RegistryLogin>> List() => Task.FromResult<IReadOnlyList<RegistryLogin>>([]);
        public Task Login(string? server, string username, string password) => Task.CompletedTask;
        public Task Logout(string server) => Task.CompletedTask;
    }
}
