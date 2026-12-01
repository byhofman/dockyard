using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Dockyard.Dashboard.Features.Resources;

namespace Dockyard.Dashboard.Controls;

// A list's column header: a click sorts the list by its column and the next one reverses it. The column the list is
// sorted by shows which way with an arrow; up is ascending.
sealed class SortHeader : Button
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<SortHeader, string?>(nameof(Text));
    public static readonly StyledProperty<object?> ColumnProperty = AvaloniaProperty.Register<SortHeader, object?>(nameof(Column));
    public static readonly StyledProperty<IListSort?> SortProperty = AvaloniaProperty.Register<SortHeader, IListSort?>(nameof(Sort));

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public object? Column { get => GetValue(ColumnProperty); set => SetValue(ColumnProperty, value); }
    public IListSort? Sort { get => GetValue(SortProperty); set => SetValue(SortProperty, value); }

    protected override Type StyleKeyOverride => typeof(Button);

    readonly TextBlock label = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly PathIcon arrow = new() { Width = 8, Height = 8, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = RelativePoint.Center };

    public SortHeader()
    {
        Classes.Add("sorthead");
        Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { label, arrow } };
        AttachedToVisualTree += (_, _) =>
        {
            arrow.Data = this.FindResource("IconChevronDown") as Geometry;
            Show();
        };
    }

    public bool IsSorted => Sort is { } sort && Equals(sort.Column, Column);

    protected override void OnClick()
    {
        base.OnClick();
        if (Sort is { } sort && Column is { } column) sort.Toggle(column);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SortProperty)
        {
            if (change.OldValue is IListSort before) before.PropertyChanged -= SortChanged;
            if (change.NewValue is IListSort after) after.PropertyChanged += SortChanged;
        }
        if (change.Property == SortProperty || change.Property == ColumnProperty || change.Property == TextProperty) Show();
    }

    void SortChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Show();

    void Show()
    {
        label.Text = Text;
        var sorted = IsSorted;
        var descending = Sort?.Descending == true;
        Classes.Set("sorted", sorted);
        arrow.IsVisible = sorted;
        arrow.RenderTransform = sorted && !descending ? new ScaleTransform(1, -1) : null;
        var name = Text ?? "";
        ToolTip.SetTip(this, sorted ? $"Sorted by {name.ToLowerInvariant()}, {(descending ? "descending" : "ascending")}. Click to reverse." : $"Sort by {name.ToLowerInvariant()}");
        AutomationProperties.SetName(this, sorted ? $"{name}, sorted {(descending ? "descending" : "ascending")}" : $"Sort by {name}");
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (Sort is { } sort) sort.PropertyChanged -= SortChanged;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Sort is { } sort)
        {
            sort.PropertyChanged -= SortChanged;
            sort.PropertyChanged += SortChanged;
        }
    }
}
