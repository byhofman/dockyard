using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Shell;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Ui")]
[Trait("Component", "Dialogs")]
public sealed class DialogFocusTests
{
    [Fact]
    public async Task Tab_and_shift_tab_stay_inside_an_open_dialog()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(DialogFocusTests).Assembly);
        var outside = await session.Dispatch(() =>
        {
            var vm = TestShell.New();
            var window = new MainWindow { DataContext = vm };
            window.Show();
            try
            {
                vm.Notices.Open(new Dialog("Pull an image", "", "Pull", _ => Task.CompletedTask, fields: [new DialogField("Image"), new DialogField("Tag")]));
                Dispatcher.UIThread.RunJobs();
                var layer = window.FindControl<Panel>("DialogLayer")!;
                var escaped = new List<string>();
                foreach (var shift in new[] { false, false, false, false, false, true, true, true, true, true })
                {
                    window.KeyPress(Key.Tab, shift ? RawInputModifiers.Shift : RawInputModifiers.None, PhysicalKey.Tab, null);
                    Dispatcher.UIThread.RunJobs();
                    if (window.FocusManager?.GetFocusedElement() is not Visual focused || !layer.IsVisualAncestorOf(focused))
                        escaped.Add(window.FocusManager?.GetFocusedElement()?.GetType().Name ?? "nothing");
                }
                return escaped;
            }
            finally { window.Close(); }
        }, CancellationToken.None);

        Assert.Empty(outside);
    }

    // A space or Enter out of habit must not apply an editor or a list nobody touched yet.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_dialog_opens_on_its_editor_or_list_and_not_on_the_button(bool editor) => HeadlessUi.Run(() =>
    {
        var vm = TestShell.New();
        var window = new MainWindow { DataContext = vm };
        window.Show();
        var field = editor ? DialogField.Code("File", "{}", Dockyard.Shared.CodeLanguage.Json) : new DialogField("Updates", choices: ["One", "Two"]);
        vm.Notices.Open(new Dialog("Change", "", "Apply", _ => Task.CompletedTask, fields: [field]));
        Dispatcher.UIThread.RunJobs();
        var focused = window.FocusManager?.GetFocusedElement();
        Assert.True(editor ? focused is AvaloniaEdit.Editing.TextArea : focused is ComboBox, $"{focused?.GetType().Name} has the focus");
        window.Close();
        return Task.CompletedTask;
    });
}
