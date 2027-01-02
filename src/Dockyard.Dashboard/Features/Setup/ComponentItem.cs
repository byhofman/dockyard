using Dockyard.Dashboard.Common;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Features.Setup;

// A facade row as a screen shows it: picked for the setup or not, and busy while something runs on it.
sealed class ComponentItem(ComponentRow row, bool isSelf) : Observable
{
    bool isPicked = row.Default || row.RequiredBecause is not null;
    string? busyText;

    public ComponentRow Row { get; } = row;
    public bool IsSelf { get; } = isSelf;
    public bool IsRequired => Row.RequiredBecause is not null;

    public bool IsPicked { get => isPicked; set => Set(ref isPicked, value || IsRequired); }
    public string? BusyText { get => busyText; set { if (Set(ref busyText, value)) Raise(nameof(IsBusy)); } }
    public bool IsBusy => busyText is not null;
    // It goes to the version the user holds it at, which can be an older one.
    public bool Moves => Row.CanUpdate && Row.Target is not null && Row.Target == Row.Newest;
    // A newer release the cooldown still holds back, and when it is offered.
    public string? UsedBy => Row.UsedBy.Count == 0 ? null : $"Used by: {string.Join(", ", Row.UsedBy)}";
    public string? WaitText => Row.WaitsUntil is { } ready && Row.Newest is { } newest ? $"{newest} offered {ready.ToLocalTime():d MMM}" : null;
}
