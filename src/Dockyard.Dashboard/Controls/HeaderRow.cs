using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace Dockyard.Dashboard.Controls;

// A list screen's top row, always one line: the first child (select-all and the title) on the left, the others
// right-aligned after it. When they do not fit beside the title, buttons with an icon show only the icon, and then the
// title gives way.
sealed class HeaderRow : Panel
{
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<HeaderRow, double>(nameof(Spacing), 8);

    // What the title keeps before the buttons lose their labels.
    public const double TitleRoom = 180;

    static HeaderRow() => AffectsMeasure<HeaderRow>(SpacingProperty);

    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    public bool IsCompact { get; private set; }

    // The actions' width with their labels, from the last measure that showed them.
    double fullWidth;

    protected override Size MeasureOverride(Size availableSize)
    {
        var visible = Children.Where(c => c.IsVisible).ToList();
        if (visible.Count == 0) return default;
        var actions = visible.Skip(1).ToList();
        foreach (var child in actions) child.Measure(Size.Infinity);
        if (!IsCompact) fullWidth = LineWidth(actions);
        var compact = actions.Count > 0 && fullWidth + Spacing + TitleRoom > availableSize.Width;
        if (compact != IsCompact)
        {
            SetCompact(compact);
            foreach (var child in actions) child.Measure(Size.Infinity);
        }
        var actionsWidth = LineWidth(actions);
        var room = Math.Max(0, availableSize.Width - (actions.Count > 0 ? actionsWidth + Spacing : 0));
        visible[0].Measure(new Size(room, double.PositiveInfinity));
        var width = visible[0].DesiredSize.Width + (actions.Count > 0 ? Spacing + actionsWidth : 0);
        var height = visible.Max(c => c.DesiredSize.Height);
        return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var visible = Children.Where(c => c.IsVisible).ToList();
        if (visible.Count == 0) return finalSize;
        var actions = visible.Skip(1).ToList();
        var actionsWidth = LineWidth(actions);
        var lead = visible[0];
        var leadWidth = Math.Min(lead.DesiredSize.Width, Math.Max(0, finalSize.Width - (actions.Count > 0 ? actionsWidth + Spacing : 0)));
        lead.Arrange(new Rect(0, (finalSize.Height - lead.DesiredSize.Height) / 2, leadWidth, lead.DesiredSize.Height));
        var x = finalSize.Width - actionsWidth;
        foreach (var child in actions)
        {
            child.Arrange(new Rect(x, (finalSize.Height - child.DesiredSize.Height) / 2, child.DesiredSize.Width, child.DesiredSize.Height));
            x += child.DesiredSize.Width + Spacing;
        }
        return finalSize;
    }

    double LineWidth(List<Control> line) =>
        line.Count == 0 ? 0 : line.Sum(c => c.DesiredSize.Width) + Spacing * (line.Count - 1);

    // A button keeps its words as its tooltip and its accessible name while only its icon shows.
    void SetCompact(bool compact)
    {
        IsCompact = compact;
        foreach (var button in Children.Skip(1).SelectMany(c => c.GetSelfAndLogicalDescendants()).OfType<Button>())
        {
            if (button.Content is not StackPanel { Classes: var classes } label || !classes.Contains("label") || !label.Children.OfType<PathIcon>().Any()) continue;
            foreach (var text in label.Children.OfType<TextBlock>())
            {
                text.IsVisible = !compact;
                if (compact && AutomationProperties.GetName(button) is not { Length: > 0 }) AutomationProperties.SetName(button, text.Text);
                if (compact && ToolTip.GetTip(button) is null) ToolTip.SetTip(button, text.Text);
            }
        }
    }
}
