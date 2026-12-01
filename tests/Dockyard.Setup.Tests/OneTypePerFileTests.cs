using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Dockyard.Setup.Tests;

// #287: a source file declares one top-level type and is named after it: Name.cs, or Name.Part.cs for a part of a
// partial type. Nested types stay inside their type's file.
public sealed class OneTypePerFileTests
{
    [Theory]
    [InlineData("src/Dockyard.Setup")]
    [InlineData("tests/Dockyard.Setup.Tests")]
    [InlineData("src/Dockyard.Agent")]
    [InlineData("src/Dockyard.Engine")]
    [InlineData("src/Dockyard.Host")]
    [InlineData("src/Dockyard.Kind")]
    [InlineData("src/Dockyard.Cli")]
    [InlineData("tests/Dockyard.Agent.Tests")]
    [InlineData("tests/Dockyard.Engine.Tests")]
    [InlineData("tests/Dockyard.Cli.Tests")]
    [InlineData("tests/Dockyard.InstallTests")]
    [InlineData("src/Shared")]
    [InlineData("src/Dockyard.Tray")]
    [InlineData("tests/Dockyard.Tray.Tests")]
    [InlineData("tests/Shared")]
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
