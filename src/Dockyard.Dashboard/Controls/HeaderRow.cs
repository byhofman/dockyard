using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace Dockyard.Dashboard.Controls;

// A list screen's top row: the first child (select-all and the title) on the left, the others right-aligned after it.
// When they do not fit beside the title, buttons with an icon show only the icon; when even those do not fit, the others
// move to a line of their own below the title.
sealed class HeaderRow : Panel
{
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<HeaderRow, double>(nameof(Spacing), 8);

    // What the title keeps before the buttons lose their labels, and then before they move below it.
    public const double TitleRoom = 180;

    static HeaderRow() => AffectsMeasure<HeaderRow>(SpacingProperty);

    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    public bool IsCompact { get; private set; }

    public bool IsWrapped { get; private set; }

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
        IsWrapped = actions.Count > 0 && actionsWidth + Spacing + TitleRoom > availableSize.Width;
        var room = IsWrapped || actions.Count == 0 ? availableSize.Width : Math.Max(0, availableSize.Width - actionsWidth - Spacing);
        visible[0].Measure(new Size(room, double.PositiveInfinity));
        var actionsHeight = actions.Count == 0 ? 0 : actions.Max(c => c.DesiredSize.Height);
        var width = IsWrapped
            ? Math.Max(visible[0].DesiredSize.Width, actionsWidth)
            : visible[0].DesiredSize.Width + (actions.Count > 0 ? Spacing + actionsWidth : 0);
        var height = IsWrapped
            ? visible[0].DesiredSize.Height + Spacing + actionsHeight
            : Math.Max(visible[0].DesiredSize.Height, actionsHeight);
        return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var visible = Children.Where(c => c.IsVisible).ToList();
        if (visible.Count == 0) return finalSize;
        var actions = visible.Skip(1).ToList();
        var actionsWidth = LineWidth(actions);
        var lead = visible[0];
        if (IsWrapped)
        {
            lead.Arrange(new Rect(0, 0, Math.Min(lead.DesiredSize.Width, finalSize.Width), lead.DesiredSize.Height));
            var top = lead.DesiredSize.Height + Spacing;
            var line = actions.Max(c => c.DesiredSize.Height);
            ArrangeActions(actions, Math.Max(0, finalSize.Width - actionsWidth), top, line);
            return finalSize;
        }
        var leadWidth = Math.Min(lead.DesiredSize.Width, Math.Max(0, finalSize.Width - (actions.Count > 0 ? actionsWidth + Spacing : 0)));
        lead.Arrange(new Rect(0, (finalSize.Height - lead.DesiredSize.Height) / 2, leadWidth, lead.DesiredSize.Height));
        ArrangeActions(actions, finalSize.Width - actionsWidth, 0, finalSize.Height);
        return finalSize;
    }

    void ArrangeActions(List<Control> actions, double x, double top, double height)
    {
        foreach (var child in actions)
        {
            child.Arrange(new Rect(x, top + (height - child.DesiredSize.Height) / 2, child.DesiredSize.Width, child.DesiredSize.Height));
            x += child.DesiredSize.Width + Spacing;
        }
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
