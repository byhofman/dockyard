using System.Collections.ObjectModel;
using Avalonia.Threading;
using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Shell;

// The window's toasts and its one modal dialog, each also written to the activity log.
sealed class Notices : Observable, INotifier
{
    const int MaxErrorToasts = 3;
    Dialog? dialog;

    public ActivityLog Activity { get; } = new();
    public ObservableCollection<Toast> Toasts { get; } = [];

    public Dialog? Dialog { get => dialog; private set { if (Set(ref dialog, value)) Raise(nameof(HasDialog)); } }
    public bool HasDialog => dialog is not null;

    public void Open(Dialog next)
    {
        if (dialog is { IsWorking: true }) return;
        next.ShowError = ShowError;
        IDisposable? working = null;
        next.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Dialog.Progress) && next.Progress is { } step) Activity.Note(step);
            else if (e.PropertyName == nameof(Dialog.IsWorking))
            {
                if (next.IsWorking) working ??= Activity.Working(next.Title);
                else { working?.Dispose(); working = null; }
            }
        };
        next.Closed += () => working?.Dispose();
        next.Closed += () => { if (Dialog == next) Dialog = null; };
        Dialog = next;
    }

    public void ShowError(string message) => Show(new Toast(message, IsError: true));

    public void ShowInfo(string message) => Show(new Toast(message, IsError: false));

    // A failure stays until it is dismissed, the oldest giving way when more pile up; news goes by itself.
    void Show(Toast toast)
    {
        Activity.Note(toast.Message, toast.IsError ? ActivityKind.Error : ActivityKind.Info);
        Toasts.Add(toast);
        if (!toast.IsError) DispatcherTimer.RunOnce(() => Toasts.Remove(toast), TimeSpan.FromSeconds(6));
        else if (Toasts.Where(t => t.IsError).Skip(MaxErrorToasts).FirstOrDefault() is not null)
            Toasts.Remove(Toasts.First(t => t.IsError));
    }

    public void DismissToast(Toast toast) => Toasts.Remove(toast);
}
