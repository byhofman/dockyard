using Avalonia.Threading;

namespace Dockyard.Dashboard.Common;

// One modal at a time, over the whole window. Confirming runs the action inside it, with its progress; a failure stays
// in the dialog so it can be read and retried, and Hide lets a long action go on with its result as a toast.
sealed class Dialog : Observable
{
    readonly Func<Dialog, Task> action;
    readonly Func<Dialog, bool>? canConfirm;
    string? progress;
    double? percent;
    string? error;
    bool working;
    bool hidden;
    bool option;

    public Dialog(string title, string message, string confirmText, Func<Dialog, Task> action,
        bool danger = false, IReadOnlyList<DialogField>? fields = null, string? optionText = null, Func<Dialog, bool>? canConfirm = null)
    {
        Title = title;
        Message = message;
        this.confirmText = confirmText;
        isDanger = danger;
        Fields = fields ?? [];
        this.optionText = optionText;
        this.action = action;
        this.canConfirm = canConfirm;
        ConfirmCommand = new Command(Confirm, () => !IsWorking && CanConfirm);
        CancelCommand = new Command(() => { if (!IsWorking) Close(); return Task.CompletedTask; });
        HideCommand = new Command(() => { hidden = true; Close(); return Task.CompletedTask; });
        foreach (var field in Fields) field.Changed += ConfirmCommand.Refresh;
    }

    public string Title { get; }
    public string Message { get; }
    public bool HasMessage => Message.Length > 0;
    // A dialog can turn into another action as its fields change, such as Apply into Recreate.
    string confirmText;
    bool isDanger;
    public string ConfirmText { get => confirmText; set { confirmText = value; Raise(nameof(ConfirmText)); } }
    public bool IsDanger { get => isDanger; set { isDanger = value; Raise(nameof(IsDanger), nameof(IsPrimary)); } }
    public bool IsPrimary => !IsDanger && !IsNotice;
    // Something to read, with nothing to confirm.
    public static Dialog Notice(string title, string message) => new(title, message, "", _ => Task.CompletedTask) { IsNotice = true };
    public bool IsNotice { get; private init; }
    public string CancelText => IsNotice ? "Close" : "Cancel";
    public IReadOnlyList<DialogField> Fields { get; }
    public double Width => Fields.Any(f => f.IsCode) ? 720 : 460;
    // It can change with the fields, or go when they leave it nothing to do; a hidden option is not taken.
    public string? OptionText
    {
        get => optionText;
        set
        {
            if (!Set(ref optionText, value)) return;
            Raise(nameof(HasOption));
            if (value is null) Option = false;
        }
    }
    string? optionText;
    public bool HasOption => OptionText is not null;
    public Command ConfirmCommand { get; }
    public Command CancelCommand { get; }
    public Command HideCommand { get; }
    public event Action? Closed;
    public Action<string>? ShowError { get; set; }
    public bool IsClosed { get; private set; }

    public bool Option { get => option; set => Set(ref option, value); }
    // A checkbox is an answer either way; only text and choices have to be filled in.
    public bool CanConfirm => canConfirm?.Invoke(this) ?? Fields.Where(f => !f.IsCheck).All(f => f.Value.Length > 0);

    public bool IsWorking
    {
        get => working;
        private set
        {
            if (!Set(ref working, value)) return;
            Raise(nameof(IsIdle));
            ConfirmCommand.Refresh();
        }
    }

    public bool IsIdle => !IsWorking;
    public string? Progress { get => progress; private set { if (Set(ref progress, value)) Raise(nameof(HasProgress)); } }
    public bool HasProgress => IsWorking;
    public double Percent => percent ?? 0;
    public bool IsIndeterminate => percent is null;
    public string? Error { get => error; private set { if (Set(ref error, value)) Raise(nameof(HasError)); } }
    public bool HasError => error is not null;

    public DialogField Field(string label) => Fields.First(f => f.Label == label);

    // From any thread: kind and the CLI report from their own.
    public void Report(string text, double? value = null)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Report(text, value));
            return;
        }
        Progress = text;
        percent = value;
        Raise(nameof(Percent), nameof(IsIndeterminate));
    }

    public async Task Confirm()
    {
        if (IsWorking || IsNotice || !CanConfirm) return;
        Error = null;
        Report("");
        IsWorking = true;
        Raise(nameof(HasProgress));
        try
        {
            await action(this);
            Close();
        }
        catch (Exception e)
        {
            var text = Failures.Explain(e, Title);
            if (hidden) ShowError?.Invoke($"{Title.TrimEnd('?')}: {text}");
            else Error = text;
        }
        finally
        {
            IsWorking = false;
            Raise(nameof(HasProgress));
        }
    }

    void Close()
    {
        if (IsClosed) return;
        IsClosed = true;
        Closed?.Invoke();
    }

    // Runs the action for each item, saying which one it is at, and goes on past failures: they are reported together.
    public async Task ForEach<T>(IReadOnlyList<T> items, string verb, Func<T, string> name, Func<T, Task> act)
    {
        var failed = new List<string>();
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            Report(items.Count == 1 ? $"{verb} {name(item)}…" : $"{verb} {i + 1} of {items.Count}: {name(item)}…", items.Count == 1 ? null : 100.0 * i / items.Count);
            try { await act(item); }
            catch (Exception e) { failed.Add($"{name(item)}: {Failures.Explain(e, verb)}"); }
        }
        if (failed.Count == 0) return;
        var done = items.Count - failed.Count;
        throw new InvalidOperationException((done > 0 ? $"{done} of {items.Count} done. " : "") + string.Join("\n", failed));
    }
}
