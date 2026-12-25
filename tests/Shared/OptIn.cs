namespace Dockyard.Tests.Shared;

// Tests that reach outside the solution: a real Docker engine, the docker command installed on this machine, or this
// Mac's keychain search list. A plain dotnet test runs none of them, so it never touches the machine's own engine,
// images, docker config or keychains; each kind runs only with its variable set to 1.
public enum OptIn { Engine, RealCli, Keychain }
