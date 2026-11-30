namespace Dockyard.Engine;

// An address for a name, as the host is to get it. A name starting with "*." stands for every name below the rest.
public sealed class NameRecord
{
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
}
