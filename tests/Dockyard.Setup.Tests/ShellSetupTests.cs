using Dockyard.Core;
using Dockyard.Hosts;
using static Dockyard.Core.ShellSetup;
using Os = Dockyard.Core.ShellTerminal.Os;
using Shell = Dockyard.Core.ShellSetup.Kind;

namespace Dockyard.Setup.Tests;

public sealed class ShellSetupTests : IDisposable
{
    readonly string home = Directory.CreateTempSubdirectory("dockyard-shell-home").FullName;

    public void Dispose() => Directory.Delete(home, recursive: true);

    string Documents => Path.Combine(home, "Documents");

    ShellPlaces Places(Os system, Func<string, bool>? installed = null, string[]? distros = null, Func<string, WslHome>? wsl = null) =>
        new(system, home, Documents, installed ?? (_ => false), () => distros ?? [], wsl ?? (d => throw new IOException($"{d} is not here")));

    [Fact]
    public void The_bash_block_is_the_setup_people_know_from_the_CKAD()
    {
        var block = Block(Part.Kubectl, Shell.Bash);

        Assert.Contains("alias k=kubectl\n", block);
        Assert.Contains("source <(kubectl completion bash)\n", block);
        Assert.Contains("complete -o default -F __start_kubectl k\n", block);
        Assert.Contains("export do=\"--dry-run=client -o yaml\"\n", block);
        Assert.Contains("export now=\"--force --grace-period 0\"\n", block);
    }

    [Fact]
    public void Zsh_fish_and_PowerShell_get_do_and_now_as_lists_so_they_become_separate_arguments()
    {
        Assert.Contains("typeset -ga do=(--dry-run=client -o yaml)", Block(Part.Kubectl, Shell.Zsh));
        Assert.Contains("set -g do --dry-run=client -o yaml\n", Block(Part.Kubectl, Shell.Fish));
        Assert.Contains("kubectl completion fish | source\n", Block(Part.Kubectl, Shell.Fish));
        Assert.Contains("$now = @('--force', '--grace-period', '0')", Block(Part.Kubectl, Shell.PowerShell));
    }

    [Fact]
    public void Dockctx_is_a_block_of_its_own_and_not_in_kubectls()
    {
        Assert.Equal("# >>> dockyard dockctx >>>\nalias dockctx='dockyard ctx'\n# <<< dockyard dockctx <<<\n", Block(Part.Dockctx, Shell.Zsh));
        Assert.Contains("alias dockctx='dockyard ctx'\n", Block(Part.Dockctx, Shell.Bash));
        Assert.Contains("alias dockctx='dockyard ctx'\n", Block(Part.Dockctx, Shell.Fish));
        Assert.Contains("function dockctx { dockyard ctx @args }\n", Block(Part.Dockctx, Shell.PowerShell));
        foreach (var kind in Enum.GetValues<Shell>()) Assert.DoesNotContain("dockctx", Block(Part.Kubectl, kind));
    }

    [Fact]
    public void The_block_goes_at_the_end_once_and_comes_out_leaving_the_rest_as_it_was()
    {
        const string profile = "export PATH=$HOME/bin:$PATH\nalias ll='ls -l'\n";

        var with = With(profile, Part.Kubectl, Shell.Bash);
        var again = With(with, Part.Kubectl, Shell.Bash);

        Assert.StartsWith(profile.TrimEnd('\n') + "\n\n" + Begin(Part.Kubectl), with);
        Assert.Equal(with, again);
        Assert.Equal(profile, Without(with, Part.Kubectl));
        Assert.Equal(Block(Part.Kubectl, Shell.Bash), With(null, Part.Kubectl, Shell.Bash));
    }

    [Fact]
    public void Each_block_comes_out_on_its_own()
    {
        var both = With(With("# mine\n", Part.Kubectl, Shell.Zsh), Part.Dockctx, Shell.Zsh);

        Assert.Equal(With("# mine\n", Part.Kubectl, Shell.Zsh), Without(both, Part.Dockctx));
        Assert.Equal(With("# mine\n", Part.Dockctx, Shell.Zsh), Without(both, Part.Kubectl));
    }

    [Fact]
    public void A_block_between_other_lines_comes_out_and_crlf_files_stay_crlf()
    {
        var profile = "first\r\n\r\n" + Block(Part.Kubectl, Shell.PowerShell).Replace("\n", "\r\n") + "\r\nlast\r\n";

        Assert.Equal("first\r\n\r\nlast\r\n", Without(profile, Part.Kubectl));
        Assert.DoesNotContain("\r\r", With("Import-Module posh-git\r\n", Part.Kubectl, Shell.PowerShell));
        Assert.Contains("\r\nSet-Alias -Name k -Value kubectl\r\n", With("Import-Module posh-git\r\n", Part.Kubectl, Shell.PowerShell));
    }

    [Fact]
    public void Windows_offers_both_PowerShells_Git_Bash_and_each_WSL_distro_and_chooses_all_but_WSL_by_itself()
    {
        File.WriteAllText(Path.Combine(home, ".bashrc"), "# mine\n");

        var shells = Available(Places(Os.Windows, id => id == "pwsh", ["Ubuntu", "Debian"]));

        Assert.Equal(["pwsh", "powershell", "bash", "wsl:Ubuntu", "wsl:Debian"], shells.Select(s => s.Id));
        Assert.Equal(["PowerShell 7", "Windows PowerShell 5", "Git Bash", "WSL: Ubuntu", "WSL: Debian"], shells.Select(s => s.Title));
        Assert.Equal(["pwsh", "powershell", "bash"], shells.Where(s => s.Default).Select(s => s.Id));
    }

    [Fact]
    public void A_shell_that_is_neither_installed_nor_has_a_profile_is_not_offered()
    {
        Assert.Equal(["powershell"], Available(Places(Os.Windows)).Select(s => s.Id));
        Assert.Equal(["bash"], Available(Places(Os.Linux)).Select(s => s.Id));
        Assert.Equal(["zsh"], Available(Places(Os.MacOS)).Select(s => s.Id));
    }

    [Fact]
    public void On_Linux_an_installed_shell_is_offered_and_one_with_a_profile_is_chosen_by_itself()
    {
        File.WriteAllText(Path.Combine(home, ".zshrc"), "# mine\n");

        var shells = Available(Places(Os.Linux, id => id is "fish" or "zsh"));

        Assert.Equal(["bash", "zsh", "fish"], shells.Select(s => s.Id));
        Assert.Equal(["bash", "zsh"], shells.Where(s => s.Default).Select(s => s.Id));
    }

    [Fact]
    public void A_WSL_distro_gets_its_login_shells_profile_and_loses_the_block_from_any_of_them()
    {
        var distro = Directory.CreateDirectory(Path.Combine(home, "wsl")).FullName;
        File.WriteAllText(Path.Combine(distro, ".bashrc"), With("# mine\n", Part.Kubectl, Shell.Bash));
        var places = Places(Os.Windows, distros: ["Ubuntu"], wsl: _ => new WslHome(distro, "/usr/bin/fish"));
        List<string> log = [];

        Add(Part.Kubectl, ["wsl:Ubuntu"], log.Add, places);
        var fish = Path.Combine(distro, ".config", "fish", "config.fish");
        Assert.Contains("kubectl completion fish | source", File.ReadAllText(fish));
        Assert.Empty(Missing(Part.Kubectl, ["wsl:Ubuntu"], places));

        Remove(Part.Kubectl, ["wsl:Ubuntu"], log.Add, places);
        Assert.Equal("", File.ReadAllText(fish));
        Assert.Equal("# mine\n", File.ReadAllText(Path.Combine(distro, ".bashrc")));
        Assert.False(File.Exists(Path.Combine(distro, ".zshrc")));
    }

    [Fact]
    public void A_WSL_distro_that_cannot_be_reached_is_said_and_missing_by_its_name()
    {
        var places = Places(Os.Windows, distros: ["Ubuntu"]);
        List<string> log = [];

        Add(Part.Kubectl, ["wsl:Ubuntu"], log.Add, places);

        Assert.Contains(log, l => l.Contains("WSL: Ubuntu") && l.Contains("Ubuntu is not here"));
        Assert.Equal(["WSL: Ubuntu"], Missing(Part.Kubectl, ["wsl:Ubuntu"], places));
    }

    [Fact]
    public void Dockctx_is_never_for_a_WSL_distro()
    {
        Assert.True(Carries("wsl:Ubuntu", Part.Kubectl));
        Assert.False(Carries("wsl:Ubuntu", Part.Dockctx));
        Assert.True(Carries("bash", Part.Dockctx));
    }

    [Fact]
    public void Applying_writes_only_the_chosen_shells_and_off_takes_only_the_block_out()
    {
        var places = Places(Os.Windows);
        var pwsh = Profiles("pwsh", places, all: false).Single().File;
        var powershell = Profiles("powershell", places, all: false).Single().File;
        Directory.CreateDirectory(Path.GetDirectoryName(powershell)!);
        File.WriteAllText(powershell, "# mine\n");
        List<string> log = [];

        Add(Part.Kubectl, ["powershell"], log.Add, places);
        Assert.Contains(Begin(Part.Kubectl), File.ReadAllText(powershell));
        Assert.False(File.Exists(pwsh));
        Assert.Single(log);

        Remove(Part.Kubectl, ["powershell", "pwsh"], log.Add, places);
        Assert.Equal("# mine\n", File.ReadAllText(powershell));
        Assert.False(File.Exists(pwsh));
    }
}

public sealed class ShellSettingTests : IDisposable
{
    readonly TempSettings settings = new();
    enum Edit { Added, Removed }
    const Edit Added = Edit.Added;
    const Edit Removed = Edit.Removed;

    readonly List<(Part Part, Edit Edit, string Shells)> applied = [];
    readonly List<Target> available = [new("bash", "bash", true), new("zsh", "zsh", false), new("wsl:Ubuntu", "WSL: Ubuntu", false)];

    public void Dispose() => settings.Dispose();

    DockyardSetup Setup(FakeHost host, Func<Part, IReadOnlyList<string>, IReadOnlyList<string>>? missing = null) => new(host, settings.Settings, new ShellProfiles
    {
        Available = () => available,
        Add = (part, ids, _) => applied.Add((part, Added, string.Join(",", ids))),
        Remove = (part, ids, _) => applied.Add((part, Removed, string.Join(",", ids))),
        Missing = missing ?? ((_, _) => []),
    });

    [Fact]
    public void Shell_profiles_are_changed_through_named_members_and_never_a_bare_flag()
    {
        var profiles = typeof(ShellProfiles).GetProperties();
        Assert.Equal(["Available", "Add", "Remove", "Missing"], profiles.Where(p => p.Name != "User" && p.Name != "EqualityContract").Select(p => p.Name));
        Assert.Empty(typeof(ShellProfiles).GetConstructors().Where(c => c.GetParameters().Length > 0 && c.GetParameters()[0].ParameterType != typeof(ShellProfiles)));
        Assert.DoesNotContain(typeof(ShellSetup).GetMethods().Where(m => m.Name is "Add" or "Remove").SelectMany(m => m.GetParameters()), p => p.ParameterType == typeof(bool));
        Assert.Null(typeof(ShellSetup).GetMethod("Apply"));
    }

    [Fact]
    public void Dockctx_is_written_with_the_dockyard_command_without_being_asked_for()
    {
        Setup(new FakeHost()).ApplyShell(_ => { });

        Assert.Contains((Part.Dockctx, Added, "bash"), applied);
        Assert.Contains((Part.Kubectl, Removed, "bash,zsh"), applied);
    }

    [Fact]
    public void Dockctx_goes_when_it_is_turned_off_or_the_dockyard_command_is_removed()
    {
        settings.Settings.Dockctx = false;
        Setup(new FakeHost()).ApplyShell(_ => { });
        settings.Settings.Dockctx = true;
        settings.Settings.RemovedComponents.Add(nameof(Component.DockyardCli));
        Setup(new FakeHost()).ApplyShell(_ => { });

        Assert.Equal([(Part.Dockctx, Removed, "bash,zsh"), (Part.Dockctx, Removed, "bash,zsh")], applied.Where(a => a.Part == Part.Dockctx));
    }

    [Fact]
    public void A_profile_that_did_not_get_dockctx_turns_its_setting_off()
    {
        var setup = Setup(new FakeHost(), (part, _) => part == Part.Dockctx ? ["/home/me/.zshrc"] : []);
        List<string> log = [];

        setup.ApplyShell(log.Add);

        Assert.False(Settings.Load(settings.File).Dockctx);
        Assert.Contains("dockctx could not be set up in /home/me/.zshrc, so the setting is off again", log);
    }

    [Fact]
    public void An_existing_settings_file_without_the_setting_has_dockctx_on()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(settings.File)!);
        File.WriteAllText(settings.File, """{ "KubectlShell": false }""");

        Assert.True(Settings.Load(settings.File).Dockctx);
    }

    [Fact]
    public void The_shells_are_the_default_ones_until_chosen_and_offered_as_a_setting()
    {
        var setup = Setup(new FakeHost());

        var definition = setup.SettingDefinitions.Single(d => d.Key == SettingDefinitions.Shells);
        Assert.Equal(SettingKind.Many, definition.Kind);
        Assert.Equal(["bash", "zsh", "wsl:Ubuntu"], definition.Choices);
        Assert.Equal(["bash", "zsh", "WSL: Ubuntu"], definition.ChoiceTitles);
        Assert.Equal("bash", setup.GetSetting(SettingDefinitions.Shells));
    }

    [Fact]
    public async Task Choosing_other_shells_takes_both_blocks_out_of_the_ones_left_and_writes_the_new_ones()
    {
        settings.Settings.KubectlShell = true;
        settings.Settings.Save();
        var setup = Setup(new FakeHost { Installed = true });

        await setup.SetSetting(SettingDefinitions.Shells, "ZSH, wsl:Ubuntu", new Progress<SetupProgress>());

        Assert.Equal("zsh,wsl:Ubuntu", setup.GetSetting(SettingDefinitions.Shells));
        Assert.Equal(["zsh", "wsl:Ubuntu"], Settings.Load(settings.File).Shells);
        Assert.Contains((Part.Kubectl, Removed, "bash"), applied);
        Assert.Contains((Part.Dockctx, Removed, "bash"), applied);
        Assert.Contains((Part.Kubectl, Added, "zsh,wsl:Ubuntu"), applied);
        Assert.Contains((Part.Dockctx, Added, "zsh"), applied);
    }

    [Fact]
    public async Task A_shell_that_is_not_here_or_none_at_all_is_refused()
    {
        var setup = Setup(new FakeHost { Installed = true });

        await Assert.ThrowsAsync<ArgumentException>(() => setup.SetSetting(SettingDefinitions.Shells, "bash,tcsh", new Progress<SetupProgress>()));
        await Assert.ThrowsAsync<ArgumentException>(() => setup.SetSetting(SettingDefinitions.Shells, " , ", new Progress<SetupProgress>()));
        Assert.Null(Settings.Load(settings.File).Shells);
    }

    [Fact]
    public async Task Setup_takes_the_shells_and_refuses_one_that_is_not_here()
    {
        var setup = Setup(new FakeHost { Installed = true });
        SetupRequest Asking(params string[] shells) => new([], [], null, false, false, Silent: true, Resume: false) { Start = false, Shells = shells };

        Assert.Equal(DockyardSetup.WrongArguments, await setup.Setup(Asking("tcsh"), new Progress<SetupProgress>(), CancellationToken.None));
        Assert.Null(Settings.Load(settings.File).Shells);
        Assert.Equal(DockyardSetup.Ok, await setup.Setup(Asking("zsh"), new Progress<SetupProgress>(), CancellationToken.None));
        Assert.Equal(["zsh"], Settings.Load(settings.File).Shells);
        Assert.Contains((Part.Dockctx, Removed, "bash"), applied);
    }

    [Fact]
    public void The_pass_at_logon_leaves_WSL_alone_and_off_takes_the_block_out_of_a_chosen_distro_too()
    {
        settings.Settings.KubectlShell = true;
        settings.Settings.Shells = ["bash", "wsl:Ubuntu"];
        Setup(new FakeHost()).ApplyShell(_ => { }, wsl: false);
        Assert.Contains((Part.Kubectl, Added, "bash"), applied);
        Assert.DoesNotContain(applied, a => a.Shells.Contains("wsl:"));

        applied.Clear();
        settings.Settings.KubectlShell = false;
        Setup(new FakeHost()).ApplyShell(_ => { });
        Assert.Contains((Part.Kubectl, Removed, "bash,zsh,wsl:Ubuntu"), applied);
    }

    [Fact]
    public async Task Uninstall_takes_the_blocks_out_of_every_shell_here_and_the_chosen_distros()
    {
        settings.Settings.Shells = ["wsl:Ubuntu"];

        await Setup(new FakeHost { Installed = true }).Uninstall(false, new Progress<SetupProgress>());

        Assert.Contains((Part.Kubectl, Removed, "bash,zsh,wsl:Ubuntu"), applied);
        Assert.Contains((Part.Dockctx, Removed, "bash,zsh,wsl:Ubuntu"), applied);
    }
}
