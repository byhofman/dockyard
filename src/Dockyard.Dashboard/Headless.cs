using Dockyard.Dashboard.Common;
using Dockyard.Setup;
using Dockyard.Shared;

namespace Dockyard.Dashboard;

// What the dashboard's command-line actions use of the facade.
interface IHeadlessSetup : IDisposable
{
    Task<int> Setup(SetupRequest request, IProgress<SetupProgress> progress, CancellationToken ct);
    Task Update(IReadOnlyList<string>? ids, IProgress<SetupProgress> progress);
    Task Add(string id, IProgress<SetupProgress> progress);
    Task Remove(string id, bool removeData, IProgress<SetupProgress> progress);
    Task Uninstall(bool removeData, IProgress<SetupProgress> progress, bool silent, IReadOnlyCollection<string> keep);
}

sealed class HeadlessSetup(DockyardSetup setup) : IHeadlessSetup
{
    public Task<int> Setup(SetupRequest request, IProgress<SetupProgress> progress, CancellationToken ct) => setup.Setup(request, progress, ct);
    public Task Update(IReadOnlyList<string>? ids, IProgress<SetupProgress> progress) => setup.Update(ids, progress);
    public Task Add(string id, IProgress<SetupProgress> progress) => setup.Add(id, progress);
    public Task Remove(string id, bool removeData, IProgress<SetupProgress> progress) => setup.Remove(id, removeData, progress);
    public Task Uninstall(bool removeData, IProgress<SetupProgress> progress, bool silent, IReadOnlyCollection<string> keep) => setup.Uninstall(removeData, progress, silent, keep);
    public void Dispose() => setup.Dispose();
}

// What Program.Run starts from; the tests bring their own.
sealed record Launch(
    Func<string[], bool> IsWorker,
    Func<string[], int> Worker,
    Func<string?, IHeadlessSetup> Setup,
    TextWriter Out,
    TextWriter Error,
    bool HasDesktop,
    Func<bool> HasTerminal,
    Action AttachConsole,
    Func<SectionId?, int> Window,
    Action<SectionId> OpenDashboard)
{
    // The console is read only once it is attached: a Windows app that looks at it before has none, and keeps none.
    public static Launch ForThisMachine(Func<SectionId?, int>? window = null) => new(
        DockyardSetup.IsElevatedWorker,
        DockyardSetup.RunElevatedWorker,
        assets => new HeadlessSetup(DockyardSetup.ForCommandLine(assets)),
        new LateWriter(() => Console.Out),
        new LateWriter(() => Console.Error),
        DockyardSetup.HasDesktop,
        () => DockyardSetup.HasTerminal,
        DockyardSetup.AttachParentConsole,
        window ?? (_ => 0),
        OpenInNewProcess);

    // A process of its own, so that this one can exit when the setup is done.
    static void OpenInNewProcess(SectionId section)
    {
        if (DashboardPipe.TrySend(new DashboardCommand.Show(section)) || Environment.ProcessPath is null) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath, DashboardPipe.Arguments(section)) { UseShellExecute = false })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Console.Error.WriteLine($"The dashboard could not be opened: {Failures.Explain(e, "open the dashboard")}");
        }
    }

    sealed class LateWriter(Func<TextWriter> target) : TextWriter
    {
        public override System.Text.Encoding Encoding => target().Encoding;
        public override void Write(char value) => target().Write(value);
        public override void Write(string? value) => target().Write(value);
        public override void WriteLine(string? value) => target().WriteLine(value);
    }
}

// The dashboard's own install, update and uninstall without a window, for winget, Homebrew and the steps the dashboard hands
// over to a copy of itself. Exit codes are the installer's.
static class Headless
{
    public static int Run(AppCommand command, IReadOnlyList<string> problems, Launch launch, out string? error)
    {
        error = null;
        if (problems.Count > 0)
        {
            return Wrong(problems, launch);
        }
        var progress = new Lines(launch.Out, launch.Error);
        try
        {
            using var setup = launch.Setup(command.Setup.Assets);
            switch (command.Action)
            {
                case AppAction.Setup:
                {
                    var code = setup.Setup(command.Setup with { Headless = !launch.HasDesktop }, progress, CancellationToken.None).GetAwaiter().GetResult();
                    if (code == DockyardSetup.Ok && command.Setup.OpenDashboard) launch.OpenDashboard(SectionId.Tools);
                    return code;
                }
                case AppAction.Update:
                    setup.Update(command.Components.Count == 0 ? null : command.Components, progress).GetAwaiter().GetResult();
                    break;
                case AppAction.Add:
                    setup.Add(command.Components[0], progress).GetAwaiter().GetResult();
                    break;
                case AppAction.Remove:
                    setup.Remove(command.Components[0], command.RemoveData, progress).GetAwaiter().GetResult();
                    break;
                default:
                    setup.Uninstall(command.RemoveData, progress, SetupArguments.Silent(command.Silent, launch.HasTerminal()), command.Components).GetAwaiter().GetResult();
                    break;
            }
            return DockyardSetup.Ok;
        }
        catch (ArgumentException e)
        {
            error = e.Message;
            launch.Error.WriteLine(e.Message);
            return DockyardSetup.WrongArguments;
        }
        // Whatever else went wrong, as a network, a process or a file can: in words, the details in the dashboard's log.
        catch (Exception e)
        {
            error = Failures.Explain(e, "headless");
            launch.Error.WriteLine(error);
            return DockyardSetup.Failed;
        }
    }

    public static int Wrong(IReadOnlyList<string> problems, Launch launch)
    {
        foreach (var problem in problems) launch.Error.WriteLine(problem);
        launch.Error.WriteLine("dockyard-dashboard --help shows what it takes.");
        return DockyardSetup.WrongArguments;
    }

    // Opening the window takes nothing but --section <name>.
    public static SectionId? Section(IReadOnlyList<string> args, out IReadOnlyList<string> problems)
    {
        List<string> found = [];
        SectionId? section = null;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "--section")
            {
                if (i + 1 < args.Count && !args[i + 1].StartsWith('-'))
                {
                    section = DashboardPipe.Section(args[++i]);
                    if (section is null) found.Add($"Unknown section {args[i]}: one of {DashboardPipe.Names}");
                }
                else found.Add("--section needs a value");
            }
            else found.Add(args[i].StartsWith('-') ? $"Unknown option {args[i]}" : $"Unexpected argument {args[i]}");
        }
        problems = found;
        return section;
    }

    sealed class Lines(TextWriter output, TextWriter error) : IProgress<SetupProgress>
    {
        public void Report(SetupProgress value)
        {
            var line = value.Step is { } step && value.Steps is { } steps ? $"[{step}/{steps}] {value.Line}" : value.Line;
            (value.Kind is SetupProgressKind.Warning or SetupProgressKind.Error ? error : output).WriteLine(line);
        }
    }
}
