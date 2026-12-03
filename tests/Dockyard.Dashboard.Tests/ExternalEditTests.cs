using Avalonia.Headless;
using Avalonia.Threading;
using Dockyard.Dashboard.Features.Setup;
using Dockyard.Dashboard.Shell;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Integration")]
[Trait("Component", "Settings")]
[Trait("Component", "ExternalEdit")]
public sealed class ExternalEditTests
{
    static string NewFolder() => Path.Combine(Path.GetTempPath(), "dockyard-edit-tests", Guid.NewGuid().ToString("N"));

    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(10);

    // Until the watcher's save reaches the UI thread, or a few seconds pass.
    static void PumpUntil(Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!done() && DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(20);
        }
    }

    // Long enough for a save the watcher saw to come back, were it to.
    static void PumpFor(TimeSpan time)
    {
        var until = DateTime.UtcNow + time;
        while (DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
    }

    [Fact]
    public async Task A_save_in_place_or_by_renaming_over_the_copy_comes_back_once_and_closing_removes_the_copy()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ExternalEditTests).Assembly);
        await session.Dispatch(() =>
        {
            var saves = new List<string>();
            var opened = new List<string>();
            var edit = new ExternalEdit(NewFolder(), "daemon.json", saves.Add, opened.Add, Settle);

            edit.Open("{}");
            Assert.Equal([edit.File], opened);
            Assert.Equal("{}", File.ReadAllText(edit.File));

            File.WriteAllText(edit.File, """{ "debug": true }""");
            PumpUntil(() => saves.Count == 1);
            Assert.Equal(["""{ "debug": true }"""], saves);

            var temp = Path.Combine(edit.Folder, "daemon.json.swp");
            File.WriteAllText(temp, """{ "debug": false }""");
            File.Move(temp, edit.File, overwrite: true);
            PumpUntil(() => saves.Count == 2);
            Assert.Equal("""{ "debug": false }""", saves[^1]);

            File.WriteAllText(edit.File, """{ "debug": false }""");
            PumpFor(TimeSpan.FromMilliseconds(300));
            Assert.Equal(2, saves.Count);

            edit.Dispose();
            Assert.False(Directory.Exists(edit.Folder));
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Open_in_editor_brings_each_save_into_the_daemon_json_dialog_which_applies_it_as_an_edit_here_would()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ExternalEditTests).Assembly);
        await session.Dispatch(() =>
        {
            var setup = new RecordingSetup();
            var item = setup.SettingDefinitions.First(d => d.Kind == SettingKind.EngineFile);
            setup.Set(item.Key, """{ "debug": false }""");
            var shell = TestShell.New(setup);
            var folder = NewFolder();
            var opened = new List<string>();
            string? engine = null;
            shell.SettingsPage.ExternalEditor = (e, saved) => { engine = e; return new ExternalEdit(folder, "daemon.json", saved, opened.Add, Settle); };

            shell.SettingsPage.Items.First(i => i.Definition.Key == item.Key).EditCommand.Execute(null);
            var dialog = shell.Notices.Dialog!;
            var field = dialog.Fields[0];
            Assert.Equal("Open in editor", field.ActionText);

            field.Text = """{ "debug": true }""";
            field.ActionCommand!.Execute(null);
            PumpUntil(() => field.HasNote);
            Assert.Equal(item.Key[SettingDefinitions.EngineFilePrefix.Length..], engine);
            Assert.Single(opened);
            Assert.Equal("""{ "debug": true }""", File.ReadAllText(opened[0]));

            File.WriteAllText(opened[0], """{ "debug": true, """);
            PumpUntil(() => field.HasProblem);
            Assert.True(field.HasProblem);

            File.WriteAllText(opened[0], """{ "log-level": "warn" }""");
            PumpUntil(() => field.Text.Contains("log-level"));
            Assert.False(field.HasProblem);

            dialog.ConfirmCommand.Execute(null);
            setup.Release();
            PumpUntil(() => dialog.IsClosed);
            Assert.Contains($$"""set {{item.Key}} { "log-level": "warn" }""", setup.Calls);
            Assert.False(Directory.Exists(folder));
        }, TestContext.Current.CancellationToken);
    }
}
