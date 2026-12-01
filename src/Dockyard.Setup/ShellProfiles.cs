using Dockyard.Core;

namespace Dockyard.Setup;

// Dockyard's blocks in the shells' profiles: the shells there are, the blocks written into or taken out of some of them, by
// id, and which of their profiles did not get one.
internal sealed record ShellProfiles
{
    public required Func<IReadOnlyList<ShellSetup.Target>> Available { get; init; }
    public required Action<ShellSetup.Part, IReadOnlyList<string>, Action<string>> Add { get; init; }
    public required Action<ShellSetup.Part, IReadOnlyList<string>, Action<string>> Remove { get; init; }
    public required Func<ShellSetup.Part, IReadOnlyList<string>, IReadOnlyList<string>> Missing { get; init; }

    public static ShellProfiles User { get; } = new()
    {
        Available = () => ShellSetup.Available(ShellPlaces.User),
        Add = (part, ids, log) => ShellSetup.Add(part, ids, log, ShellPlaces.User),
        Remove = (part, ids, log) => ShellSetup.Remove(part, ids, log, ShellPlaces.User),
        Missing = (part, ids) => ShellSetup.Missing(part, ids, ShellPlaces.User).ToList(),
    };
}
