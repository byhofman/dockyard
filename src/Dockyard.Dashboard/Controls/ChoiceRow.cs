using Avalonia.Controls;

namespace Dockyard.Dashboard.Controls;

// A radio choice that is checked only by its binding: a click runs its command, which can ask first or fail, so the
// choice must not move until the thing it names has.
sealed class ChoiceRow : RadioButton
{
    protected override Type StyleKeyOverride => typeof(ChoiceRow);

    protected override void Toggle() { }
}
