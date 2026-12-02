namespace Dockyard.Dashboard.Parts.Files;

// What a folder is besides a folder, such as a volume mounted there; Open, when there is one, goes to that.
sealed record FolderMark(string Text, string Tip, Func<Task>? Open = null)
{
    public bool CanOpen => Open is not null;
}
