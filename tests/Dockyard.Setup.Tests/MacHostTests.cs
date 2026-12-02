using Dockyard.Core;
using Dockyard.Hosts;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Hosts.Mac")]
public sealed class MacHostTests
{
    [Fact]
    public void Dockyard_is_installed_when_the_engine_is_set_up_and_either_app_is_there()
    {
        var dashboard = Path.Combine(MacBundles.AppBase, MacLayout.DashboardName);
        string[] engine = [MacLayout.VmConfig, MacLayout.Docker];
        Assert.True(MacBundles.IsInstalled(new HashSet<string>([.. engine, MacLayout.CliExe]).Contains));
        Assert.True(MacBundles.IsInstalled(new HashSet<string>([.. engine, dashboard]).Contains));
        Assert.False(MacBundles.IsInstalled(new HashSet<string>(engine).Contains));
        Assert.False(MacBundles.IsInstalled(new HashSet<string>([MacLayout.VmConfig, MacLayout.CliExe, dashboard]).Contains));
    }

    [Fact]
    public void Launch_agent_starts_the_tray_at_login()
    {
        var plist = MacLaunchd.LaunchAgentPlist("/Applications/Dockyard Tray.app/Contents/MacOS/dockyard-tray");
        Assert.Contains("<string>com.byhofman.dockyard</string>", plist);
        Assert.Contains("<key>ProgramArguments</key>\n    <array>\n        <string>/Applications/Dockyard Tray.app/Contents/MacOS/dockyard-tray</string>\n    </array>", plist);
        Assert.Contains("<key>RunAtLoad</key>\n    <true/>", plist);
    }

    [Fact]
    public void Admin_shell_escapes_for_applescript()
    {
        var args = MacScripts.AdminShell("echo '/Users/me/.dockyard/bin' > /etc/paths.d/dockyard");
        Assert.Equal("-e", args[0]);
        Assert.Equal("do shell script \"echo '/Users/me/.dockyard/bin' > /etc/paths.d/dockyard\" with administrator privileges", args[1]);
        Assert.Contains("\\\"x\\\"", MacScripts.AdminShell("echo \"x\"")[1]);
    }

    [Fact]
    public void The_PATH_gets_a_folder_only_root_can_write_and_not_this_users_own()
    {
        var script = MacScripts.PathsEntry("501", "/Users/me/.dockyard/bin");

        Assert.EndsWith("echo /usr/local/dockyard/bin > /etc/paths.d/dockyard && chmod 644 /etc/paths.d/dockyard", script);
        Assert.Contains("chown root:wheel /usr/local/dockyard /usr/local/dockyard/bin", script);
        foreach (var command in new[] { "docker", "kind", "docker-credential-osxkeychain" })
            Assert.Contains($"> /usr/local/dockyard/bin/{command} && chmod 755 /usr/local/dockyard/bin/{command}", script);
    }

    [Fact]
    public void A_command_on_the_PATH_runs_this_users_copy_for_this_user_alone()
    {
        var wrapper = MacScripts.Wrapper("501", "/Users/O'Brien/.dockyard/bin", "docker");

        Assert.StartsWith("#!/bin/sh\n[ \"$(id -u)\" = 501 ] || {", wrapper);
        Assert.Contains("exit 127", wrapper);
        Assert.EndsWith("exec '/Users/O'\\''Brien/.dockyard/bin/docker' \"$@\"\n", wrapper);
    }

    [Fact]
    public void A_command_that_Homebrew_brought_runs_from_Homebrew_when_this_user_has_no_copy_of_Dockyard_s()
    {
        var wrapper = MacScripts.Wrapper("501", "/Users/me/.dockyard/bin", "kubectl", "/opt/homebrew/bin");

        Assert.Contains("[ -x '/Users/me/.dockyard/bin/kubectl' ] || exec '/opt/homebrew/bin/kubectl' \"$@\"\n", wrapper);
        Assert.EndsWith("exec '/Users/me/.dockyard/bin/kubectl' \"$@\"\n", wrapper);
        foreach (var command in new[] { "kubectl", "helm" })
            Assert.Contains($"> /usr/local/dockyard/bin/{command} && chmod 755", MacScripts.PathsEntry("501", "/Users/me/.dockyard/bin", "/opt/homebrew/bin"));
    }

    [Fact]
    public void Wrappers_written_before_Homebrew_or_before_kubectl_are_written_again()
    {
        var shared = Directory.CreateTempSubdirectory("dockyard-wrappers").FullName;
        try
        {
            foreach (var command in MacScripts.SharedCommands)
                File.WriteAllText(Path.Combine(shared, command), MacScripts.Wrapper("501", "/Users/me/.dockyard/bin", command));
            Assert.True(MacScripts.WrappersAreCurrent("501", "/Users/me/.dockyard/bin", null, shared));
            Assert.False(MacScripts.WrappersAreCurrent("501", "/Users/me/.dockyard/bin", "/opt/homebrew/bin", shared));

            File.Delete(Path.Combine(shared, "helm"));
            Assert.False(MacScripts.WrappersAreCurrent("501", "/Users/me/.dockyard/bin", null, shared));
        }
        finally { Directory.Delete(shared, recursive: true); }
    }

    [Theory]
    [InlineData("plain", "'plain'")]
    [InlineData("O'Brien", "'O'\\''Brien'")]
    [InlineData("$(reboot)", "'$(reboot)'")]
    public void Shell_values_are_quoted_whatever_they_hold(string value, string quoted) => Assert.Equal(quoted, Shell.ShQuote(value));

    [Fact]
    public void PowerShell_values_are_quoted_whatever_they_hold() => Assert.Equal("'C:\\Users\\O''Brien'", Shell.PsQuote("C:\\Users\\O'Brien"));

    [Fact]
    public void Reads_docker_version_from_release_file() =>
        Assert.Equal(new Version(29, 9, 2), MacReleases.DockerVersion("VERSION=1.0.0\nDOCKER_VERSION=29.9.2\n"));
}
