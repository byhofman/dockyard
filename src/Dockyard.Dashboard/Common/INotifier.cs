namespace Dockyard.Dashboard.Common;

// What a screen tells the person: a toast, a question in the one modal dialog, and the activity log.
interface INotifier
{
    ActivityLog Activity { get; }

    void ShowError(string message);

    void ShowInfo(string message);

    void Open(Dialog dialog);
}
