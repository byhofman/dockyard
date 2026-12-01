using Dockyard.Dashboard.Common;
using Dockyard.Setup;
using Dockyard.Shared;

namespace Dockyard.Dashboard;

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
