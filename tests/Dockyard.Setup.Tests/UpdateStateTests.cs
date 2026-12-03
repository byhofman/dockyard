using Dockyard.Core;
using Xunit;

namespace Dockyard.Setup.Tests;

// updates.json is read by every app of every version installed side by side: its format stays as it is.
[Trait("Kind", "Unit")]
[Trait("Component", "Updates")]
public sealed class UpdateStateTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("dockyard-update-state-").FullName;
    string File => Path.Combine(folder, "updates.json");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void Updates_json_is_the_sorted_ids_with_an_update_on_one_line()
    {
        UpdateState.Checked(folder, [("tray", true), ("Compose", true), ("cli", false)]);

        Assert.Equal("""["Compose","tray"]""", System.IO.File.ReadAllText(File));
    }

    [Fact]
    public void A_file_written_before_reads_back_and_keeps_its_format_through_a_check_and_an_update()
    {
        System.IO.File.WriteAllText(File, """["cli","dashboard"]""");

        Assert.Equal(["cli", "dashboard"], UpdateState.Read(folder)!.Order(StringComparer.Ordinal));
        UpdateState.Checked(folder, [("tray", true)]);
        Assert.Equal("""["cli","dashboard","tray"]""", System.IO.File.ReadAllText(File));
        UpdateState.Updated(folder, ["dashboard"]);
        Assert.Equal("""["cli","tray"]""", System.IO.File.ReadAllText(File));
    }
}
