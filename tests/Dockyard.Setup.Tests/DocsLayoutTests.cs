namespace Dockyard.Setup.Tests;

[Trait("Kind", "Architecture")]
[Trait("Component", "Docs")]
public sealed class DocsLayoutTests
{
    static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Dockyard.slnx"))) root = Path.GetDirectoryName(root)!;
        return root;
    }

    [Fact]
    public void Docs_holds_only_what_the_docs_standard_allows()
    {
        var allowed = new[] { "decisions.md", "research", "specs", "audits" };
        var entries = Directory.EnumerateFileSystemEntries(Path.Combine(Root(), "docs")).Select(Path.GetFileName);

        Assert.Empty(entries.Except(allowed));
    }

    [Fact]
    public void Every_image_the_readme_shows_is_in_the_repository()
    {
        var root = Root();
        var readme = File.ReadAllText(Path.Combine(root, "README.md"));
        var images = System.Text.RegularExpressions.Regex.Matches(readme, @"!\[[^\]]*\]\(([^)\s]+)\)").Select(m => m.Groups[1].Value).ToArray();

        Assert.NotEmpty(images);
        Assert.All(images, image => Assert.True(File.Exists(Path.Combine(root, image)), $"README shows {image}, which is missing"));
    }
}
