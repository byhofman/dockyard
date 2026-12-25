namespace Dockyard.Tests.Shared;

static class OptInGate
{
    public static string Variable(OptIn kind) => kind switch
    {
        OptIn.Engine => "DOCKYARD_ENGINE_TESTS",
        OptIn.Keychain => "DOCKYARD_KEYCHAIN_TESTS",
        _ => "DOCKYARD_CLI_TESTS",
    };

    public static string? SkipReason(OptIn kind) => Environment.GetEnvironmentVariable(Variable(kind)) == "1" ? null : kind switch
    {
        OptIn.Engine => $"Runs against a real Docker engine; set {Variable(kind)}=1",
        OptIn.Keychain => $"Adds a keychain to this Mac's search list for the test; set {Variable(kind)}=1",
        _ => $"Runs the docker command on this machine; set {Variable(kind)}=1",
    };
}
