using Dockyard.Setup;
using Dockyard.Tests.Shared;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Architecture")]
[Trait("Component", "Layering")]
public sealed class LayeringTests
{
    static readonly string[] Layers = ["Dockyard.Core", "Dockyard.Hosts", "Dockyard.Setup"];

    static int Layer(Type type)
    {
        while (type.DeclaringType is { } outer) type = outer;
        var ns = type.Namespace ?? "";
        for (var i = Layers.Length - 1; i >= 0; i--)
            if (ns == Layers[i] || ns.StartsWith(Layers[i] + ".", StringComparison.Ordinal)) return i;
        return -1;
    }

    [Fact]
    public void Core_and_Hosts_never_reach_back_into_a_higher_layer()
    {
        var assembly = typeof(DockyardSetup).Assembly;
        var backReferences = assembly.GetTypes()
            .Where(t => Layer(t) >= 0 || t.Namespace?.StartsWith("Dockyard.Shared", StringComparison.Ordinal) == true)
            .SelectMany(t => TypeUses.Of(t).Where(used => used.Assembly == assembly && Layer(used) > Layer(t)).Select(used => $"{Name(t)} -> {Name(used)}"))
            .Distinct()
            .Order()
            .ToArray();

        Assert.True(backReferences.Length == 0, string.Join(Environment.NewLine, backReferences));
    }

    [Fact]
    public void A_file_declares_the_namespace_of_its_folder()
    {
        var src = Path.Combine(Root(), "src", "Dockyard.Setup");
        var wrong = new[] { ("Core", "Dockyard.Core"), ("Hosts", "Dockyard.Hosts") }
            .SelectMany(pair => Directory.EnumerateFiles(Path.Combine(src, pair.Item1), "*.cs", SearchOption.AllDirectories)
                .Where(file => !File.ReadLines(file).Any(line => line.Trim() == $"namespace {pair.Item2};"))
                .Select(file => Path.GetRelativePath(src, file)))
            .Concat(Directory.EnumerateFiles(src, "*.cs", SearchOption.TopDirectoryOnly)
                .Where(file => !File.ReadLines(file).Any(line => line.Trim() == "namespace Dockyard.Setup;"))
                .Select(Path.GetFileName))
            .ToArray();

        Assert.Empty(wrong);
    }

    [Fact]
    public void The_scan_sees_a_reference_made_only_inside_a_method_body()
    {
        Assert.Contains(typeof(Layered), TypeUses.Of(typeof(LayeringProbe)));
    }

    sealed class Layered;

    static class LayeringProbe
    {
        public static object Make() => new Layered();
    }

    static string Name(Type type) => type.FullName ?? type.Name;

    static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Dockyard.slnx"))) root = Path.GetDirectoryName(root)!;
        return root;
    }
}
