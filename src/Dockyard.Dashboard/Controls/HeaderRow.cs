using Avalonia;
using Avalonia.Controls;

namespace Dockyard.Dashboard.Controls;

// A list screen's top row: the first child (select-all and the title) on the left, the others right-aligned after it.
// When they do not fit beside the title they go to the lines below, so the title and every action stay in view.
sealed class HeaderRow : Panel
{
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<HeaderRow, double>(nameof(Spacing), 8);

    static HeaderRow() => AffectsMeasure<HeaderRow>(SpacingProperty);

    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    List<List<Control>> lines = [];

    protected override Size MeasureOverride(Size availableSize)
    {
        var visible = Children.Where(c => c.IsVisible).ToList();
        foreach (var child in visible) child.Measure(Size.Infinity);
        if (visible.Count > 0 && visible[0].DesiredSize.Width > availableSize.Width)
            visible[0].Measure(new Size(availableSize.Width, double.PositiveInfinity));
        lines = Lines(visible, availableSize.Width);
        var width = lines.Count == 0 ? 0 : lines.Max(LineWidth);
        var height = lines.Sum(l => l.Max(c => c.DesiredSize.Height)) + Spacing * Math.Max(0, lines.Count - 1);
        return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var y = 0.0;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var height = line.Max(c => c.DesiredSize.Height);
            var start = 0;
            if (i == 0)
            {
                var lead = line[0];
                lead.Arrange(new Rect(0, y + (height - lead.DesiredSize.Height) / 2, Math.Min(lead.DesiredSize.Width, finalSize.Width), lead.DesiredSize.Height));
                start = 1;
            }
            var x = i == 0 ? finalSize.Width - LineWidth(line[start..]) : 0;
            foreach (var child in line[start..])
            {
                child.Arrange(new Rect(x, y + (height - child.DesiredSize.Height) / 2, child.DesiredSize.Width, child.DesiredSize.Height));
                x += child.DesiredSize.Width + Spacing;
            }
            y += height + Spacing;
        }
        return finalSize;
    }

    double LineWidth(List<Control> line) =>
        line.Count == 0 ? 0 : line.Sum(c => c.DesiredSize.Width) + Spacing * (line.Count - 1);

    List<List<Control>> Lines(List<Control> children, double width)
    {
        if (children.Count == 0) return [];
        if (children.Count == 1 || LineWidth(children) <= width) return [children];
        var result = new List<List<Control>> { new() { children[0] }, new() { children[1] } };
        foreach (var child in children.Skip(2))
        {
            var current = result[^1];
            if (LineWidth(current) + Spacing + child.DesiredSize.Width <= width) current.Add(child);
            else result.Add([child]);
        }
        return result;
    }
}
