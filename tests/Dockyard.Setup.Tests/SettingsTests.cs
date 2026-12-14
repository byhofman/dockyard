using Dockyard.Core;
using Xunit;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Settings")]
public class SettingsTests
{
    [Fact]
    public void A_stale_copy_saves_only_what_it_changed()
    {
        using var temp = new TempSettings();
        temp.Settings.Save();
        var setup = Settings.Load(temp.File);
        var other = Settings.Load(temp.File);

        other.KubectlShell = true;
        other.Save();
        setup.Source = ToolSource.Dockyard;
        setup.Save();

        var now = Settings.Load(temp.File);
        Assert.True(now.KubectlShell);
        Assert.Equal(ToolSource.Dockyard, now.Source);
        Assert.True(setup.KubectlShell);
    }

    [Fact]
    public void The_Dockyard_source_round_trips()
    {
        using var temp = new TempSettings();
        Directory.CreateDirectory(Path.GetDirectoryName(temp.File)!);
        File.WriteAllText(temp.File, """{ "Source": "dockyard" }""");
        var settings = Settings.Load(temp.File);
        Assert.Equal(ToolSource.Dockyard, settings.Source);

        settings.Source = ToolSource.PackageManager;
        settings.Save();
        Assert.Contains("\"Source\": \"package-manager\"", File.ReadAllText(temp.File));
    }

    [Fact]
    public void The_source_defaults_to_the_package_manager()
    {
        using var temp = new TempSettings();
        Assert.Equal(ToolSource.PackageManager, Settings.Load(temp.File).Source);
    }

    [Fact]
    public void Reload_takes_every_property_another_process_saved_so_the_next_save_keeps_them()
    {
        using var temp = new TempSettings();
        temp.Settings.Save();
        var stale = Settings.Load(temp.File);
        var other = Settings.Load(temp.File);
        foreach (var property in SettingsJson.Default.Settings.Properties)
            property.Set!(other, Changed(property.Name, property.Get!(other)));
        other.Save();
        var expected = File.ReadAllText(temp.File);

        stale.Reload();
        stale.StartActiveAtLogon = !stale.StartActiveAtLogon;
        stale.Save();
        stale.StartActiveAtLogon = !stale.StartActiveAtLogon;
        stale.Save();

        Assert.Equal(expected, File.ReadAllText(temp.File));
    }

    // A value unlike the default for every type settings.json holds; a property of a new type has to be taught here.
    static object Changed(string name, object? value) => value switch
    {
        bool on => !on,
        int minutes => minutes + 7,
        ToolSource source => source == ToolSource.Dockyard ? ToolSource.PackageManager : ToolSource.Dockyard,
        Dictionary<string, string> held => new Dictionary<string, string>(held) { ["changed"] = "1.0.0" },
        List<string> list => (List<string>)[.. list, "changed"],
        null when name == nameof(Settings.Shells) => new List<string> { "changed" },
        _ => throw new InvalidOperationException($"Teach this test a changed value for settings.json's {name}"),
    };

    [Fact]
    public void Settings_json_keeps_its_format()
    {
        using var temp = new TempSettings();
        temp.Settings.KubectlShell = true;
        temp.Settings.RemovedComponents.Add("kind");
        temp.Settings.Save();

        Assert.Equal("""
            {
              "StopOtherOnSwitch": true,
              "StartActiveAtLogon": true,
              "RemovedComponents": [
                "kind"
              ],
              "HttpsEnabled": false,
              "ContainerDomains": true,
              "Source": "package-manager",
              "KubectlShell": true,
              "Dockctx": true,
              "Shells": null,
              "IncludePrereleases": false,
              "FreeMemoryAfterMinutes": 5,
              "StopEngineAfterMinutes": 0,
              "UpdateCooldownDays": 0,
              "TargetVersions": {},
              "DeclaredDomains": []
            }
            """.ReplaceLineEndings("\n"), File.ReadAllText(temp.File).ReplaceLineEndings("\n"));
        Assert.True(Settings.Load(temp.File).KubectlShell);
    }
}
