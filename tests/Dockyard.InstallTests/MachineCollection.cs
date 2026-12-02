namespace Dockyard.InstallTests;

// Every install test changes the one machine it runs on, so they run one at a time.
[CollectionDefinition(Name)]
public sealed class MachineCollection
{
    public const string Name = "Machine";
}
