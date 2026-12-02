using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Dockyard.Dashboard.Shell;

// The title row's search box widens a little while it has focus. Both widths are a MaxWidth in the row's star column, so
// a narrow window keeps the box narrower still and it never reaches the controls beside it.
static class SearchWidth
{
    public const double Rest = 300;
    public const double Focused = 380;
    public static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(150);

    public static void Animate(TextBox box, bool reducedMotion) =>
        box.Transitions = reducedMotion ? null : [new DoubleTransition { Property = Layoutable.MaxWidthProperty, Duration = Duration, Easing = new CubicEaseOut() }];
}
