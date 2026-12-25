using Dockyard.Core;
using Dockyard.Hosts;
using Xunit;

namespace Dockyard.Setup.Tests;

// #284: a setting is defined once, with what reading and changing it does, so no key falls through to another's handler.
[Trait("Kind", "Unit")]
[Trait("Component", "Settings")]
public sealed class SettingRegistryTests : IDisposable
{
    static readonly EngineInfo Linux = new(EngineId.Linux, "Linux", "Linux containers", "", "ctx", "unix:///x");
    static readonly EngineInfo Windows = new(EngineId.Windows, "Windows", "Windows containers", "", "win", "npipe:////./pipe/x");
    static readonly ShellSetup.Target Bash = new("bash", "Bash", true);

    readonly TempSettings settings = new();
    readonly ProgressLines progress = new();

    public void Dispose() => settings.Dispose();

    DockyardSetup For(FakeHost host) => Facade.For(host, settings, shells: ShellProfilesFor.Nothing with { Available = () => [Bash] });

    [Fact]
    public void Each_setting_reads_its_own_value_and_only_an_engine_file_reads_an_engine()
    {
        var host = new FakeHost { EngineTable = [Linux, Windows] };
        host.EngineFiles[EngineId.Linux] = """{ "debug": true }""";
        host.EngineFiles[EngineId.Windows] = """{ "group": "admins" }""";
        var setup = For(host);

        foreach (var definition in setup.SettingDefinitions)
        {
            host.EngineReads.Clear();
            var value = setup.GetSetting(definition.Key);
            if (definition.Kind == SettingKind.EngineFile)
            {
                var engine = definition.Key == SettingDefinitions.EngineFilePrefix + "win" ? EngineId.Windows : EngineId.Linux;
                Assert.Equal([engine], host.EngineReads);
                Assert.Equal(host.EngineFiles[engine], value);
            }
            else
            {
                Assert.Empty(host.EngineReads);
                Assert.DoesNotContain("{", value, StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [InlineData("engine-file:mac")]
    [InlineData("engine-file:")]
    [InlineData("engine-file:linux ")]
    [InlineData("a-setting-added-without-its-entry")]
    public async Task A_key_that_is_not_a_setting_here_fails_and_reads_no_engine_file(string key)
    {
        var host = new FakeHost { EngineTable = [Linux, Windows] };
        host.EngineFiles[EngineId.Windows] = """{ "group": "admins" }""";
        var setup = For(host);

        Assert.Throws<ArgumentException>(() => setup.GetSetting(key));
        await Assert.ThrowsAsync<ArgumentException>(() => setup.SetSetting(key, "{}", progress));
        await Assert.ThrowsAsync<ArgumentException>(() => setup.CheckSetting(key, "{}"));
        Assert.Throws<ArgumentException>(() => setup.Overridden(key, "{}"));
        Assert.Empty(host.EngineReads);
        Assert.Empty(host.EngineWrites);
    }

    [Fact]
    public void Overridden_is_for_engine_files_only()
    {
        var setup = For(new FakeHost { EngineTable = [Linux, Windows] });
        Assert.Throws<ArgumentException>(() => setup.Overridden(SettingDefinitions.KubectlShell, "{}"));
        Assert.Equal(["hosts"], setup.Overridden(SettingDefinitions.EngineFilePrefix + "win", """{ "hosts": [] }"""));
    }

    [Fact]
    public async Task An_engine_file_is_applied_to_its_own_engine()
    {
        var host = new FakeHost { EngineTable = [Linux, Windows] };
        var setup = For(host);

        await setup.SetSetting(SettingDefinitions.EngineFilePrefix + "win", """{ "group": "admins" }""", progress);
        await setup.SetSetting(SettingDefinitions.EngineFilePrefix + "linux", """{ "debug": true }""", progress);

        Assert.Equal([(EngineId.Windows, """{ "group": "admins" }"""), (EngineId.Linux, """{ "debug": true }""")], host.EngineWrites);
    }

    [Fact]
    public void Every_setting_is_listed_once_and_only_engine_files_name_an_engine()
    {
        var all = SettingDefinitions.Entries([Linux, Windows], [Bash], vm: true);
        Assert.Equal(all.Count, all.Select(s => s.Definition.Key).Distinct().Count());
        Assert.All(all, s => Assert.Equal(s.Definition.Kind == SettingKind.EngineFile, s.Engine is not null));
    }
}
