using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Dockyard.Setup.Tests;

// #287: a source file declares one top-level type and is named after it: Name.cs, or Name.Part.cs for a part of a
// partial type. Nested types stay inside their type's file.
[Trait("Kind", "Architecture")]
[Trait("Component", "Layering")]
public sealed class OneTypePerFileTests
{
    public static TheoryData<string> Folders()
    {
        var folders = new TheoryData<string>();
        foreach (var parent in new[] { "src", "tests", "tools" })
            foreach (var dir in Directory.EnumerateDirectories(Path.Combine(Root(), parent)).Order(StringComparer.Ordinal))
                folders.Add($"{parent}/{Path.GetFileName(dir)}");
        return folders;
    }

    [Fact]
    public void Every_csharp_file_is_in_a_folder_the_rule_covers()
    {
        var root = Root();
        var outside = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => !f.Split('/').Any(part => part is "bin" or "obj"))
            .Where(f => f.Split('/') is not ["src" or "tests" or "tools", _, _, ..])
            .ToList();
        Assert.True(outside.Count == 0, string.Join("\n", outside));
    }

    [Theory]
    [MemberData(nameof(Folders))]
    public void Every_file_declares_one_top_level_type_named_after_it(string folder)
    {
        var root = Path.Combine(Root(), folder);
        var wrong = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(root, f).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Select(f => Problem(Path.GetFileName(f), File.ReadAllText(f)) is { } problem
                ? $"{Path.GetRelativePath(root, f).Replace('\\', '/')}: {problem}"
                : null)
            .OfType<string>()
            .Order()
            .ToList();
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Theory]
    [InlineData("Probe.cs", "namespace N; sealed class Probe { sealed record Inner; enum Kind { A } }", null)]
    [InlineData("Probe.cs", "namespace N { static class Probe<T>; }", null)]
    [InlineData("Probe.cs", "namespace N; public delegate void Probe();", null)]
    [InlineData("Probe.Part.cs", "namespace N; partial class Probe;", null)]
    [InlineData("Probe.axaml.cs", "namespace N; public partial class Probe;", null)]
    [InlineData("Program.cs", "System.Console.WriteLine();", null)]
    [InlineData("Probe.cs", "namespace N; class Probe; record Other;", "declares Other, Probe")]
    [InlineData("Probe.cs", "namespace N; class Probe; enum Kind { A }", "declares Kind, Probe")]
    [InlineData("Probe.cs", "namespace N; class Probe; file sealed class Helper;", "declares Helper, Probe")]
    [InlineData("Probe.cs", "namespace N; class Probe; delegate void Done();", "declares Done, Probe")]
    [InlineData("Probe.cs", "namespace N { namespace M { interface IOther; } }", "declares IOther, not Probe")]
    [InlineData("Probe.Part.cs", "namespace N; class Probe;", "declares Probe, not Probe.Part")]
    [InlineData("Probes.cs", "namespace N; class Probe;", "declares Probe, not Probes")]
    public void The_rule_sees_every_kind_of_top_level_type(string file, string source, string? problem)
    {
        Assert.Equal(problem, Problem(file, source));
    }

    static string? Problem(string fileName, string source)
    {
        var types = TopLevel(CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot().Members).ToList();
        var names = types.Select(t => t.Name).Distinct().Order(StringComparer.Ordinal).ToList();
        if (names.Count == 0) return null;
        if (names.Count > 1) return $"declares {string.Join(", ", names)}";

        var name = names[0];
        var stem = fileName[..^".cs".Length];
        if (stem == name) return null;
        if (stem.StartsWith(name + ".", StringComparison.Ordinal) && types.All(t => t.Partial)) return null;
        return $"declares {name}, not {stem}";
    }

    static IEnumerable<(string Name, bool Partial)> TopLevel(IEnumerable<MemberDeclarationSyntax> members)
    {
        foreach (var member in members)
            switch (member)
            {
                case BaseNamespaceDeclarationSyntax ns:
                    foreach (var type in TopLevel(ns.Members)) yield return type;
                    break;
                case BaseTypeDeclarationSyntax type:
                    yield return (type.Identifier.Text, type.Modifiers.Any(SyntaxKind.PartialKeyword));
                    break;
                case DelegateDeclarationSyntax d:
                    yield return (d.Identifier.Text, false);
                    break;
            }
    }

    static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Dockyard.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("Dockyard.slnx not found above " + AppContext.BaseDirectory);
    }
}
