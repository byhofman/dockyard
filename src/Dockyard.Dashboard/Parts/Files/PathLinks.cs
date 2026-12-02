using System.Text.RegularExpressions;

namespace Dockyard.Dashboard.Parts.Files;

// The absolute Linux paths in a value, such as KUBECONFIG=/etc/kubernetes/admin.conf or each entry of a PATH list. A path
// starts at the start of the value or after a space or one of = : , ; " ' ( [ and is never part of a URL; a path with a
// shell variable or a wildcard in it names no one file, so it is left out.
static partial class PathLinks
{
    public const int MaxPaths = 100;

    public readonly record struct Span(int Start, int Length, string Path);

    static readonly char[] Ends = [':', ';', ',', '"', '\'', '(', ')', '[', ']', '<', '>', '|', '`'];
    static readonly char[] Starts = ['=', ':', ',', ';', '"', '\'', '(', '['];
    static readonly char[] Patterns = ['$', '*', '?', '{', '}', '\\'];

    public static IReadOnlyList<Span> Find(string value)
    {
        List<Span> spans = [];
        var urls = Url().Matches(value).Select(m => (m.Index, End: m.Index + m.Length)).ToList();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != '/' || (i > 0 && !char.IsWhiteSpace(value[i - 1]) && Array.IndexOf(Starts, value[i - 1]) < 0)) continue;
            if (urls.FirstOrDefault(u => i >= u.Index && i < u.End) is { End: > 0 } url)
            {
                i = url.End - 1;
                continue;
            }
            var end = i + 1;
            while (end < value.Length && !char.IsWhiteSpace(value[end]) && Array.IndexOf(Ends, value[end]) < 0) end++;
            var text = value[i..end];
            var path = text.TrimEnd('.', '/');
            i = end - 1;
            if (path.Length < 2 || path.StartsWith("//", StringComparison.Ordinal) || path.IndexOfAny(Patterns) >= 0) continue;
            spans.Add(new Span(i - text.Length + 1, path.Length, path));
        }
        return spans;
    }

    [GeneratedRegex(@"[A-Za-z][A-Za-z0-9+.\-]*://\S*")]
    private static partial Regex Url();
}
