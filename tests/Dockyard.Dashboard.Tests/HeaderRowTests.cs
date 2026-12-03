using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dockyard.Dashboard.Controls;
using Dockyard.Dashboard.Features.Containers;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Engine.Transport;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Ui")]
[Trait("Component", "HeaderRow")]
public sealed class HeaderRowTests
{
    public static TheoryData<double> Widths => new() { 1100, 800, 420, 240 };

    static void Set(object target, string member, object? value)
    {
        var type = target.GetType();
        if (type.GetField(member, BindingFlags.Instance | BindingFlags.NonPublic) is { } field) field.SetValue(target, value);
        else type.GetProperty(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(target, value);
    }

    static EngineSession Session()
    {
        var session = new EngineSession();
        Set(session, "client", new DockerClient(DockerEndpoint.Parse("unix:///nonexistent.sock")));
        Set(session, "ContextName", "dockyard");
        Set(session, "State", SessionState.Connected);
        return session;
    }

    static ContainerSummary Container(string id, string name, bool dockyards) => new()
    {
        Id = id + new string('0', 63),
        Names = ["/" + name],
        Image = "img-" + name,
        State = "exited",
        Status = "exited",
        Labels = dockyards ? new() { [ContainerLabels.Service] = name } : null,
    };

    static Rect InWindow(Visual visual, Window window) =>
        new(visual.TranslatePoint(default, window)!.Value, visual.Bounds.Size);

    // Every text of the title side stays clear of every control after it, and draws inside its own bounds.
    static void AssertNoOverlap(Window window, double width)
    {
        window.Width = width;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var row = window.GetVisualDescendants().OfType<HeaderRow>().Single();
        var visible = row.Children.Where(c => c.IsVisible).ToList();
        var texts = visible[0].GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).ToList();
        Assert.NotEmpty(texts);
        foreach (var text in texts)
        {
            var bounds = InWindow(text, window);
            Assert.True(text.TextLayout.WidthIncludingTrailingWhitespace <= text.Bounds.Width + 0.5,
                $"'{text.Text}' draws {text.TextLayout.WidthIncludingTrailingWhitespace:0} wide in {text.Bounds.Width:0} at {width}");
            foreach (var action in visible.Skip(1))
            {
                var other = InWindow(action, window);
                Assert.False(bounds.Intersects(other), $"'{text.Text}' {bounds} overlaps {action.GetType().Name} {other} at {width}");
            }
        }
        foreach (var action in visible.Skip(1))
            Assert.True(InWindow(action, window).X >= -0.5, $"{action.GetType().Name} starts left of the window at {width}");
    }

    [Theory]
    [MemberData(nameof(Widths))]
    public Task The_containers_summary_never_runs_under_the_show_dockyards_checkbox(double width) => HeadlessUi.Run(() =>
    {
        var shell = TestShell.New();
        var session = Session();
        session.Containers.Reset([
            Container("1", "contoso-web-1", false), Container("2", "contoso-db-1", false), Container("3", "fabrikam-worker-1", false),
            Container("4", "northwind-api-1", false), Container("5", "dockyard-dns", true), Container("6", "dockyard-proxy", true),
            Container("7", "dockyard-nfs", true),
        ]);
        var vm = TestSections.Containers(shell, session);
        vm.Store.ShowSystem = false;
        Assert.EndsWith("3 of Dockyard's hidden", vm.Summary);
        var window = new Window { Width = 1100, Height = 600, Content = new ContainersView { DataContext = vm } };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var box = window.GetVisualDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, "Show Dockyard's containers"));
            AssertNoOverlap(window, width);
            Assert.True(box.IsEffectivelyVisible);
            var summary = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == vm.Summary);
            Assert.False(InWindow(summary, window).Intersects(InWindow(box, window)));
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Theory]
    [MemberData(nameof(Widths))]
    public Task The_images_summary_never_runs_under_its_filters_or_buttons(double width) => HeadlessUi.Run(() =>
    {
        var shell = TestShell.New();
        var vm = TestSections.Images(shell, Session());
        Set(vm, "images", Enumerable.Range(0, 12).Select(i => new ImageSummary { Id = "sha256:" + new string((char)('a' + i), 64), RepoTags = [$"contoso/service-{i}:latest"] }).ToList());
        vm.GetType().GetMethod("Recompute", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, []);
        var window = new Window { Width = 1100, Height = 600, Content = new ImagesView { DataContext = vm } };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            AssertNoOverlap(window, width);
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_actions_move_below_the_title_when_even_their_icons_do_not_fit_beside_it() => HeadlessUi.Run(() =>
    {
        var title = new Border { Width = 200, Height = 30 };
        var box = new CheckBox { Content = "Show Dockyard's containers", Width = 220, Height = 24 };
        var row = new HeaderRow { Children = { title, box } };
        var window = new Window { Width = 800, Height = 300, Content = row };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.False(row.IsWrapped);
            Assert.Equal(title.Bounds.Center.Y, box.Bounds.Center.Y, 1.0);

            window.Width = 380;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(row.IsWrapped);
            Assert.True(box.Bounds.Top >= title.Bounds.Bottom);
            Assert.Equal(380, box.Bounds.Right, 0.6);
            Assert.Equal(30 + row.Spacing + box.DesiredSize.Height, row.DesiredSize.Height, 0.6);

            window.Width = 800;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.False(row.IsWrapped);
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });
}
