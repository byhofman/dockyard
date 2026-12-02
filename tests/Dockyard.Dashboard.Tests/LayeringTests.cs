using System.Text.RegularExpressions;
using Dockyard.Tests.Shared;

namespace Dockyard.Dashboard.Tests;

// The dashboard's layers, lowest first (docs/decisions.md): each uses only the ones below it, and a feature uses no other
// feature.
[Trait("Kind", "Architecture")]
[Trait("Component", "Layering")]
public sealed partial class LayeringTests
{
    const string Root = "Dockyard.Dashboard";
    static readonly string[] Layers = ["Common", "Store", "Controls", "Parts", "Sections", "Features", "Shell"];

    // The app itself (App, Program) is above every layer; -1 is a namespace outside the dashboard.
    static int Layer(string ns)
    {
        if (ns != Root && !ns.StartsWith(Root + ".", StringComparison.Ordinal)) return -1;
        var first = ns == Root ? "" : ns[(Root.Length + 1)..].Split('.')[0];
        var at = Array.IndexOf(Layers, first);
        return at >= 0 ? at : Layers.Length;
    }

    static string? Feature(string ns) =>
        ns.StartsWith(Root + ".Features.", StringComparison.Ordinal) ? ns[(Root.Length + ".Features.".Length)..].Split('.')[0] : null;

    static bool Forbidden(string from, string to) =>
        Layer(from) >= 0 && Layer(to) >= 0
        && (Layer(to) > Layer(from) || Feature(from) is { } own && Feature(to) is { } other && own != other);

    static string NamespaceOf(Type type)
    {
        while (type.DeclaringType is { } outer) type = outer;
        return type.Namespace ?? "";
    }

    [Fact]
    public void No_type_uses_a_layer_above_its_own_or_another_feature()
    {
        var assembly = typeof(Dockyard.Dashboard.Shell.ShellViewModel).Assembly;
        var backReferences = assembly.GetTypes()
            .SelectMany(t => TypeUses.Of(t).Where(used => used.Assembly == assembly && Forbidden(NamespaceOf(t), NamespaceOf(used))).Select(used => $"{Name(t)} -> {Name(used)}"))
            .Distinct()
            .Order()
            .ToArray();

        Assert.True(backReferences.Length == 0, string.Join(Environment.NewLine, backReferences));
    }

    // Compiled bindings and templates run in helpers Avalonia generates, so a view's own namespaces are read from its file.
    [Fact]
    public void No_view_names_a_layer_above_its_own_or_another_feature()
    {
        var src = Source();
        var backReferences = Directory.EnumerateFiles(src, "*.axaml", SearchOption.AllDirectories)
            .Where(file => !IsBuildOutput(src, file))
            .SelectMany(file =>
            {
                var text = File.ReadAllText(file);
                var own = XamlClass().Match(text) is { Success: true } m ? m.Groups["ns"].Value : NamespaceOf(src, file);
                return XamlNamespace().Matches(text).Select(n => n.Groups["ns"].Value)
                    .Where(ns => Forbidden(own, ns))
                    .Select(ns => $"{Path.GetRelativePath(src, file)} -> {ns}");
            })
            .Order()
            .ToArray();

        Assert.True(backReferences.Length == 0, string.Join(Environment.NewLine, backReferences));
    }

    [Theory]
    [InlineData("Dockyard.Dashboard.Common", "Dockyard.Dashboard.Store", true)]
    [InlineData("Dockyard.Dashboard.Features.Containers", "Dockyard.Dashboard.Shell", true)]
    [InlineData("Dockyard.Dashboard.Features.Containers", "Dockyard.Dashboard.Features.Clusters", true)]
    [InlineData("Dockyard.Dashboard.Shell", "Dockyard.Dashboard", true)]
    [InlineData("Dockyard.Dashboard.Features.Containers", "Dockyard.Dashboard.Features.Containers", false)]
    [InlineData("Dockyard.Dashboard.Features.Containers", "Dockyard.Dashboard.Sections", false)]
    [InlineData("Dockyard.Dashboard.Shell", "Dockyard.Dashboard.Features.Clusters", false)]
    [InlineData("Dockyard.Dashboard", "Dockyard.Dashboard.Shell", false)]
    [InlineData("Dockyard.Dashboard.Common", "Dockyard.Engine", false)]
    public void The_rule_reads_each_namespace_s_layer_and_feature(string from, string to, bool forbidden) =>
        Assert.Equal(forbidden, Forbidden(from, to));

    [Fact]
    public void A_file_declares_the_namespace_of_its_folder()
    {
        var src = Source();
        var wrong = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(file => !IsBuildOutput(src, file))
            .Where(file => !File.ReadLines(file).Any(line => line.Trim() == $"namespace {NamespaceOf(src, file)};"))
            .Select(file => Path.GetRelativePath(src, file))
            .ToArray();

        Assert.Empty(wrong);
    }

    static string NamespaceOf(string src, string file)
    {
        var folder = Path.GetRelativePath(src, Path.GetDirectoryName(file)!);
        return folder == "." ? Root : $"{Root}.{folder.Replace(Path.DirectorySeparatorChar, '.')}";
    }

    static bool IsBuildOutput(string src, string file) =>
        Path.GetRelativePath(src, file).Split(Path.DirectorySeparatorChar)[0] is "bin" or "obj";

    static string Name(Type type) => type.FullName ?? type.Name;

    static string Source([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        var dir = Path.GetDirectoryName(here);
        while (dir is not null && !File.Exists(Path.Combine(dir, "Dockyard.slnx"))) dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir ?? throw new InvalidOperationException("The repository is not above " + here), "src", Root);
    }

    [GeneratedRegex(@"x:Class=""(?<ns>[\w.]+)\.\w+""")]
    private static partial Regex XamlClass();

    [GeneratedRegex(@"xmlns:\w+=""using:(?<ns>[\w.]+)""")]
    private static partial Regex XamlNamespace();
}
