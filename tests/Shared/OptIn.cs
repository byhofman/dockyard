namespace Dockyard.Tests.Shared;

// Tests that reach outside the solution: a real Docker engine, or the docker command installed on this machine. A plain
// dotnet test runs neither, so it never touches the machine's own engine, images or docker config; each kind runs only
// with its variable set to 1.
public enum OptIn { Engine, RealCli }
