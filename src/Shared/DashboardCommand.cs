namespace Dockyard.Shared;

// What the tray, the CLI and a second dashboard ask the running dashboard: one line on its per-user pipe.
abstract record DashboardCommand
{
    public sealed record Show(SectionId? Section = null) : DashboardCommand;
    public sealed record Quit : DashboardCommand;

    public string ToWire() => this switch
    {
        Show { Section: { } section } => "show " + DashboardPipe.Wire(section),
        Show => "show",
        Quit => "quit",
        _ => throw new InvalidOperationException(GetType().Name),
    };

    // A section this dashboard does not know, from an older or newer sender, still shows the window.
    public static DashboardCommand? Parse(string line) => line switch
    {
        "quit" => new Quit(),
        "show" => new Show(),
        _ when line.StartsWith("show ", StringComparison.Ordinal) => new Show(DashboardPipe.Section(line["show ".Length..])),
        _ => null,
    };
}
