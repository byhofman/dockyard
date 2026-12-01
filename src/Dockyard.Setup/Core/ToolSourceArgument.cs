namespace Dockyard.Core;

public static class ToolSourceArgument
{
    public static string Argument(this ToolSource source) => source == ToolSource.Dockyard ? "dockyard" : "package-manager";

    public static ToolSource? Parse(string? argument) => argument switch
    {
        "dockyard" => ToolSource.Dockyard,
        "package-manager" => ToolSource.PackageManager,
        _ => null,
    };
}
