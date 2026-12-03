using Avalonia.Controls;
using Avalonia.Layout;
using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Controls;

// The All / In use / Unused filter of a list whose items something may use, over a UsageFilter as its DataContext.
sealed class UsageFilterBar : Border
{
    readonly Button all = Segment("All", null);
    readonly Button used = Segment("Used", "Used by a container, running or not");
    readonly Button unused = Segment("Unused", "No container uses it");
    UsageFilter? filter;

    static Button Segment(string kind, string? tip)
    {
        var b = new Button { CommandParameter = kind };
        b.Classes.Add("segment");
        if (tip is not null) ToolTip.SetTip(b, tip);
        return b;
    }

    public UsageFilterBar()
    {
        VerticalAlignment = VerticalAlignment.Center;
        Classes.Add("filter");
        Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { all, used, unused } };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (filter is not null) filter.PropertyChanged -= Update;
        filter = DataContext as UsageFilter;
        if (filter is null) return;
        filter.PropertyChanged += Update;
        foreach (var b in new[] { all, used, unused }) b.Command = filter.ShowCommand;
        Update(null, null!);
    }

    void Update(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (filter is null) return;
        all.Content = filter.AllText;
        used.Content = filter.UsedText;
        unused.Content = filter.UnusedText;
        all.Classes.Set("selected", filter.IsAll);
        used.Classes.Set("selected", filter.IsUsed);
        unused.Classes.Set("selected", filter.IsUnused);
    }
}
