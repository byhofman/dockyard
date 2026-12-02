using System.Text;
using System.Text.RegularExpressions;

namespace Dockyard.Setup.Tests;

// #287 for the Mac helper: a Swift file declares one top-level type and is named after it: Name.swift, or
// Name.Part.swift for a file that only extends Name. Nested types stay inside their type's file; a file of top-level
// code (main.swift) declares none.
[Trait("Kind", "Architecture")]
[Trait("Component", "Layering")]
public sealed partial class SwiftOneTypePerFileTests
{
    // Written by SwiftContractTests in the shape of the C# contract it mirrors: one file the agent and the helper share.
    static readonly string[] Generated = ["Sources/DockyardVMCore/AgentContract.swift"];

    [Fact]
    public void Every_swift_file_declares_one_top_level_type_named_after_it()
    {
        var root = Path.Combine(Root(), "macos", "DockyardVM");
        var files = new[] { "Sources", "Tests" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.swift", SearchOption.AllDirectories))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => !f.Split('/').Contains(".build"))
            .ToList();
        Assert.NotEmpty(files);
        Assert.All(Generated, g => Assert.Contains(g, files));

        var wrong = files
            .Except(Generated)
            .Select(f => Problem(Path.GetFileName(f), File.ReadAllText(Path.Combine(root, f))) is { } problem ? $"{f}: {problem}" : null)
            .OfType<string>()
            .Order()
            .ToList();
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Theory]
    [InlineData("Probe.swift", "public struct Probe { struct Inner {} enum Kind { case a } }", null)]
    [InlineData("Probe.swift", "final class Probe<T>: NSObject, Delegate {\n    class func make() {}\n}", null)]
    [InlineData("Probe.swift", "typealias Probe = (Int) -> Void", null)]
    [InlineData("Probe.swift", "#if os(macOS)\nimport AppKit\nfinal class Probe {}\n#endif", null)]
    [InlineData("Probe.swift", "enum Probe {}\nextension Probe: Equatable {}", null)]
    [InlineData("Probe.Part.swift", "extension Probe {\n    func more() {}\n}", null)]
    [InlineData("main.swift", "let x = 1\nfunc log() {}\nswitch x { default: break }", null)]
    [InlineData("Probe.swift", "struct Probe { let a = \"} struct Other {\" }", null)]
    [InlineData("Probe.swift", "struct Probe { let a = #\"{\"x\":\"}\"}\"# }", null)]
    [InlineData("Probe.swift", "struct Probe { let a = \"\\(b ? \"}\" : \"{\")\" }", null)]
    [InlineData("Probe.swift", "struct Probe { let a = \"\"\"\n  } class Other {\n  \"\"\" }", null)]
    [InlineData("Probe.swift", "// class Other\n/* struct Other { /* nested */ } */\nstruct Probe {}", null)]
    [InlineData("Probe.swift", "struct Probe {}\nstruct Other {}", "declares Other, Probe")]
    [InlineData("Probe.swift", "public enum Probe {}\npublic typealias Done = () -> Void", "declares Done, Probe")]
    [InlineData("Probe.swift", "final class Probe {}\nprotocol Other {}", "declares Other, Probe")]
    [InlineData("Probe.swift", "struct Probe {}\nextension Other {}", "declares Other, Probe")]
    [InlineData("Probe.swift", "actor Other {}", "declares Other, not Probe")]
    [InlineData("Probe.Part.swift", "struct Probe {}", "declares Probe, not Probe.Part")]
    [InlineData("Probes.swift", "struct Probe {}", "declares Probe, not Probes")]
    public void The_rule_sees_every_kind_of_top_level_type(string file, string source, string? problem)
    {
        Assert.Equal(problem, Problem(file, source));
    }

    static string? Problem(string fileName, string source)
    {
        var declarations = TopLevel(source).ToList();
        var names = declarations.Select(d => d.Name).Distinct().Order(StringComparer.Ordinal).ToList();
        if (names.Count == 0) return null;
        if (names.Count > 1) return $"declares {string.Join(", ", names)}";

        var name = names[0];
        var stem = fileName[..^".swift".Length];
        if (stem == name) return null;
        if (stem.StartsWith(name + ".", StringComparison.Ordinal) && declarations.All(d => d.Kind == "extension")) return null;
        return $"declares {name}, not {stem}";
    }

    static IEnumerable<(string Kind, string Name)> TopLevel(string source)
    {
        var code = Code(source);
        var outside = new StringBuilder();
        var depth = 0;
        foreach (var c in code)
        {
            if (c == '{') depth++;
            if (depth == 0) outside.Append(c);
            if (c == '}') { depth--; outside.Append(' '); }
        }
        return Declaration().Matches(outside.ToString()).Select(m => (m.Groups[1].Value, m.Groups[2].Value));
    }

    // The source with comments and string literals blanked out, so only the code's own braces and keywords are left.
    static string Code(string source)
    {
        var output = new StringBuilder();
        var i = 0;
        Skip(source, ref i, output, closing: null);
        return output.ToString();
    }

    static void Skip(string s, ref int i, StringBuilder output, char? closing)
    {
        var parens = 0;
        while (i < s.Length)
        {
            if (closing is ')' && s[i] == '(') parens++;
            if (closing is ')' && s[i] == ')' && parens-- == 0) { i++; return; }
            if (At(s, i, "//")) { while (i < s.Length && s[i] != '\n') i++; continue; }
            if (At(s, i, "/*")) { BlockComment(s, ref i); output.Append(' '); continue; }
            var hashes = 0;
            while (i + hashes < s.Length && s[i + hashes] == '#') hashes++;
            if (i + hashes < s.Length && s[i + hashes] == '"')
            {
                i += hashes;
                StringLiteral(s, ref i, hashes);
                output.Append(' ');
                continue;
            }
            output.Append(s[i]);
            i++;
        }
    }

    static void BlockComment(string s, ref int i)
    {
        var depth = 0;
        while (i < s.Length)
        {
            if (At(s, i, "/*")) { depth++; i += 2; continue; }
            if (At(s, i, "*/")) { i += 2; if (--depth == 0) return; continue; }
            i++;
        }
    }

    static void StringLiteral(string s, ref int i, int hashes)
    {
        var multiline = At(s, i, "\"\"\"");
        var quote = multiline ? "\"\"\"" : "\"";
        var end = quote + new string('#', hashes);
        var escape = "\\" + new string('#', hashes);
        i += quote.Length;
        while (i < s.Length)
        {
            if (At(s, i, end)) { i += end.Length; return; }
            if (At(s, i, escape + "("))
            {
                i += escape.Length + 1;
                Skip(s, ref i, new StringBuilder(), closing: ')');
                continue;
            }
            if (At(s, i, escape)) { i += escape.Length + 1; continue; }
            i++;
        }
    }

    static bool At(string s, int i, string text) => string.CompareOrdinal(s, i, text, 0, text.Length) == 0;

    [GeneratedRegex(@"(?<![\w.])(class|struct|enum|protocol|actor|typealias|extension)\s+([A-Za-z_]\w*)")]
    private static partial Regex Declaration();

    static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Dockyard.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("Dockyard.slnx not found above " + AppContext.BaseDirectory);
    }
}
