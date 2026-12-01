namespace Dockyard.Shared;

// Where the dashboard opens. The tray, the command line and --section name them by their lower-case id, never by the
// title a section shows.
enum SectionId
{
    Containers,
    Images,
    Volumes,
    Networks,
    Builds,
    Disk,
    Settings,
    Tools,
    Registries,
    Setup,
}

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

static class DashboardPipe
{
    public static string Wire(SectionId section) => section.ToString().ToLowerInvariant();

    public static SectionId? Section(string wire) =>
        Enum.GetValues<SectionId>().Cast<SectionId?>().FirstOrDefault(s => Wire(s!.Value).Equals(wire.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string Names => string.Join(", ", Enum.GetValues<SectionId>().Select(Wire));

    // The arguments that open a new dashboard on the section.
    public static string[] Arguments(SectionId? section) => section is { } s ? ["--section", Wire(s)] : [];

    // False when no dashboard runs for this user.
    public static bool TrySend(DashboardCommand command) => LocalPipe.TrySend(LocalPipe.DashboardName, command.ToWire());
}
