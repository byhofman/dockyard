namespace Dockyard.Setup;

// Installed and Newest are versions, null when it is not there or has no release. Source is where it comes from, as people
// know it: winget, Homebrew, apt, dnf or Dockyard. Needs is what it depends on or what uses it. Flag is its name for --with, --without and component add, null when it cannot be added or removed.
public sealed record ComponentRow(string Id, string Title, string Group, string? Installed, string? Newest, string Source, string? RequiredBecause, string? Needs, string? Flag, bool CanAdd, bool CanRemove, bool CanUpdate)
{
    // Removing it can take images and containers along, as for an engine.
    public bool HasData { get; init; }
    // It is one of Dockyard's engines, whose images and containers uninstalling can delete.
    public bool HoldsContainers { get; init; }
    // Picked when a setup screen opens: what a new install has without being asked, or on an existing install what is there.
    public bool Default { get; init; }
    // What the command line calls it: its flag, or a name of its own when it has none.
    public string Name { get; init; } = "";
    // The version the user holds it at, null when it follows the newest.
    public string? Target { get; init; }
    // Why no version can be chosen for it, null when one can.
    public string? NoVersionBecause { get; init; }
    // The day a newer release is offered, when the cooldown holds it back; null when nothing waits.
    public DateTime? WaitsUntil { get; init; }
    // Why a newer release is not offered: the rule about versions it would break. Null when none stands in the way.
    public string? HeldBack { get; init; }
    // The version before the last update, to go back to; null when there is none.
    public string? Previous { get; init; }
    // The installed components and the parts of Dockyard that do not work without it, and what it does not work without.
    public IReadOnlyList<string> UsedBy { get; init; } = [];
    public IReadOnlyList<string> Uses { get; init; } = [];
    // Why the check for a newer release failed, null when it did not.
    public string? CheckError { get; init; }
}
