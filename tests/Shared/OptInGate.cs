namespace Dockyard.Tests.Shared;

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
