namespace Dockyard.Engine;

// What the engine says of one path in a container: Mode is Go's file mode, whose type bits sit above the permissions.
public sealed record PathStat(string Name, long Size, uint Mode, string? LinkTarget)
{
    public bool IsDirectory => (Mode & DirectoryBit) != 0;
    public bool IsLink => (Mode & LinkBit) != 0;

    const uint DirectoryBit = 1u << 31;
    const uint LinkBit = 1u << 27;
}
