using Dockyard.Core;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "ShellProfiles")]
public class ShellBlockTests
{
    static ShellPlaces Places(string home) =>
        new(ShellTerminal.Os.Linux, home, Path.Combine(home, "Documents"), _ => false, () => [], d => throw new IOException(d));

    [Fact]
    public void A_block_without_its_end_is_recognised_and_not_added_to()
    {
        var broken = $"before\n{ShellSetup.Begin(ShellSetup.Part.Kubectl)}\nalias k=kubectl\n";
        Assert.True(ShellSetup.HasBrokenBlock(broken, ShellSetup.Part.Kubectl));
        Assert.False(ShellSetup.HasBrokenBlock(ShellSetup.With("before\n", ShellSetup.Part.Kubectl, ShellSetup.Kind.Bash), ShellSetup.Part.Kubectl));
        Assert.False(ShellSetup.HasBrokenBlock("nothing of Dockyard's\n", ShellSetup.Part.Kubectl));
    }

    [Fact]
    public void Missing_names_each_profile_without_the_whole_block()
    {
        var home = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var places = Places(home);
            string[] shells = ["bash", "zsh"];
            Assert.Equal(2, ShellSetup.Missing(ShellSetup.Part.Kubectl, shells, places).Count());
            ShellSetup.Add(ShellSetup.Part.Kubectl, shells, _ => { }, places);
            Assert.Empty(ShellSetup.Missing(ShellSetup.Part.Kubectl, shells, places));
            var zshrc = Path.Combine(home, ".zshrc");
            File.WriteAllText(zshrc, $"{ShellSetup.Begin(ShellSetup.Part.Kubectl)}\nalias k=kubectl\n");
            Assert.Equal([zshrc], ShellSetup.Missing(ShellSetup.Part.Kubectl, shells, places));
        }
        finally { Directory.Delete(home, recursive: true); }
    }

    [Fact]
    public void Applying_leaves_a_profile_with_a_broken_block_as_it_is()
    {
        var home = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var bashrc = Path.Combine(home, ".bashrc");
            var broken = $"before\n{ShellSetup.Begin(ShellSetup.Part.Kubectl)}\nalias k=kubectl\n";
            File.WriteAllText(bashrc, broken);
            var lines = new List<string>();
            ShellSetup.Add(ShellSetup.Part.Kubectl, ["bash"], lines.Add, Places(home));
            Assert.Equal(broken, File.ReadAllText(bashrc));
            Assert.Contains(lines, l => l.Contains("without its end"));
        }
        finally { Directory.Delete(home, recursive: true); }
    }
}
