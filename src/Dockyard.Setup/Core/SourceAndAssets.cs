namespace Dockyard.Core;

// --source and --assets as setup reads them, on its own command line and on its elevated worker's.
static class SourceAndAssets
{
    public static ToolSource? Source(string? value, ICollection<string> problems)
    {
        var source = ToolSourceArgument.Parse(value);
        if (value is not null && source is null) problems.Add("--source is dockyard or package-manager");
        return source;
    }

    public static string? Assets(string? value, ICollection<string> problems)
    {
        if (value is null) return null;
        if (!Directory.Exists(value)) problems.Add("--assets needs a folder that exists");
        return Path.GetFullPath(value);
    }
}
