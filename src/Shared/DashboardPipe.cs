namespace Dockyard.Shared;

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
